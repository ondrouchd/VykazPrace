using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace VykazPrace.Api;

public static class DataRecoveryEndpoints
{
    public static void MapDataRecovery(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin/data").RequireAuthorization("SuperAdmin");

        admin.MapGet("/export", async (AppDb db, AuditLog audit, ClaimsPrincipal actor) =>
        {
            var bundle = await ReadDatabaseAsync(db);
            var preservedAdmins = bundle.Users.Where(user => user.Role == "SuperAdmin")
                .Select(user => new AppUser { Id = user.Id, Username = user.Username, Role = user.Role })
                .ToArray();
            DataRecoveryBundleArchive.Validate(bundle, preservedAdmins);
            var bytes = DataRecoveryBundleArchive.Write(bundle);
            audit.DataExported(actor.UserId(), bundle.Counts);
            return Results.File(bytes, "application/zip",
                $"vykazprace-zaloha-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.zip");
        });

        admin.MapPost("/import/preview", async (HttpRequest request, AppDb db) =>
        {
            var upload = await ReadUploadAsync(request);
            if (upload.Error is not null) return Validation.Error(upload.Error);
            try
            {
                var bundle = DataRecoveryBundleArchive.Read(upload.Bytes!);
                var preservedAdmins = await db.Users.AsNoTracking()
                    .Where(user => user.Role == "SuperAdmin").ToListAsync();
                DataRecoveryBundleArchive.Validate(bundle, preservedAdmins);
                return Results.Ok(new { counts = bundle.Counts });
            }
            catch (DataRecoveryException exception)
            {
                return Validation.Error(exception.Message);
            }
        });

        admin.MapPost("/import", async (HttpRequest request, AppDb db, IConfiguration configuration,
            IPasswordHasher<AppUser> hasher, ClaimsPrincipal actor, AuditLog audit) =>
        {
            var form = await ReadFormAsync(request);
            if (form.Error is not null) return Validation.Error(form.Error);
            if (!string.Equals(form.Confirmation, DataRecoveryBundleArchive.ConfirmationPhrase,
                    StringComparison.Ordinal))
                return Validation.Error($"Pro potvrzení napište přesně: {DataRecoveryBundleArchive.ConfirmationPhrase}");

            var upload = await ReadUploadAsync(request, form.Form);
            if (upload.Error is not null) return Validation.Error(upload.Error);
            DataRecoveryBundle bundle;
            try
            {
                bundle = DataRecoveryBundleArchive.Read(upload.Bytes!);
            }
            catch (DataRecoveryException exception)
            {
                return Validation.Error(exception.Message);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await db.Database.ExecuteSqlRawAsync("""
                LOCK TABLE "ControllerWorkerAssignments", "Customers", "Entries", "Orders", "Users",
                    "WorkerCustomerAssignments" IN ACCESS EXCLUSIVE MODE
                """);
            var preservedAdmins = await db.Users.AsNoTracking()
                .Where(user => user.Role == "SuperAdmin").ToListAsync();
            try
            {
                DataRecoveryBundleArchive.Validate(bundle, preservedAdmins);
            }
            catch (DataRecoveryException exception)
            {
                return Validation.Error(exception.Message);
            }

            var before = await ReadDatabaseAsync(db);
            await SaveVerifiedPreRestoreBackupAsync(before, preservedAdmins, configuration,
                request.HttpContext.RequestAborted);

            await db.Entries.ExecuteDeleteAsync();
            await db.WorkOrders.ExecuteDeleteAsync();
            await db.WorkerCustomerAssignments.ExecuteDeleteAsync();
            await db.ControllerWorkerAssignments.ExecuteDeleteAsync();
            await db.Users.Where(user => user.Role != "SuperAdmin").ExecuteDeleteAsync();
            await db.Customers.ExecuteDeleteAsync();
            db.ChangeTracker.Clear();

            db.Customers.AddRange(bundle.Customers.Select(customer => new Customer
            {
                Id = customer.Id,
                Name = customer.Name,
                OfficialName = customer.OfficialName,
                Alias = customer.Alias,
                Active = customer.Active
            }));
            db.Users.AddRange(bundle.Users.Where(user => user.Role != "SuperAdmin").Select(user =>
            {
                var restored = new AppUser
                {
                    Id = user.Id,
                    Username = user.Username,
                    DisplayName = user.DisplayName,
                    Role = user.Role,
                    Active = user.Active,
                    SecurityStamp = Guid.NewGuid(),
                    ProfilePhotoContentType = user.ProfilePhotoContentType,
                    ProfilePhoto = user.ProfilePhotoBase64 is null
                        ? null
                        : Convert.FromBase64String(user.ProfilePhotoBase64)
                };
                restored.PasswordHash = hasher.HashPassword(restored, RandomNumberGenerator.GetHexString(64));
                return restored;
            }));
            db.WorkerCustomerAssignments.AddRange(bundle.WorkerCustomerAssignments.Select(assignment =>
                new WorkerCustomerAssignment
                {
                    WorkerId = assignment.WorkerId,
                    CustomerId = assignment.CustomerId
                }));
            db.ControllerWorkerAssignments.AddRange(bundle.ControllerWorkerAssignments.Select(assignment =>
                new ControllerWorkerAssignment
                {
                    ControllerId = assignment.ControllerId,
                    WorkerId = assignment.WorkerId
                }));
            db.WorkOrders.AddRange(bundle.WorkOrders.Select(order => new WorkOrder
            {
                Id = order.Id,
                CustomerId = order.CustomerId,
                Number = order.Number,
                Task = order.Task,
                EstimatedPrice = order.EstimatedPrice,
                Approved = order.Approved,
                Active = order.Active,
                CreatedAt = order.CreatedAt.UtcDateTime,
                Version = order.Version
            }));
            db.Entries.AddRange(bundle.Entries.Select(entry => new WorkEntry
            {
                Id = entry.Id,
                UserId = entry.UserId,
                CustomerId = entry.CustomerId,
                WorkOrderId = entry.WorkOrderId,
                Date = entry.Date,
                Description = entry.Description,
                Hours = entry.Hours,
                StartTime = entry.StartTime,
                EndTime = entry.EndTime,
                CalculatedHours = entry.CalculatedHours,
                ExtraHours = entry.ExtraHours,
                IsNonBillable = entry.IsNonBillable,
                CreatedAt = entry.CreatedAt.UtcDateTime,
                Version = entry.Version
            }));
            await db.SaveChangesAsync(request.HttpContext.RequestAborted);
            await transaction.CommitAsync(request.HttpContext.RequestAborted);

            audit.DataRestored(actor.UserId(), bundle.Counts);
            return Results.Ok(new { counts = bundle.Counts, preservedSuperAdmins = preservedAdmins.Count });
        });
    }

    private static async Task<DataRecoveryBundle> ReadDatabaseAsync(AppDb db)
    {
        var customers = await db.Customers.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        var users = await db.Users.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        var workerCustomerAssignments = await db.WorkerCustomerAssignments.AsNoTracking()
            .OrderBy(row => row.WorkerId).ThenBy(row => row.CustomerId).ToListAsync();
        var controllerWorkerAssignments = await db.ControllerWorkerAssignments.AsNoTracking()
            .OrderBy(row => row.ControllerId).ThenBy(row => row.WorkerId).ToListAsync();
        var orders = await db.WorkOrders.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        var entries = await db.Entries.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        return new DataRecoveryBundle(DateTimeOffset.UtcNow,
            customers.Select(row => new RecoveryCustomer(row.Id, row.Name, row.Alias, row.Active,
                row.OfficialName)).ToArray(),
            users.Select(row => new RecoveryUser(row.Id, row.Username, row.DisplayName, row.Role, row.Active,
                row.ProfilePhotoContentType, row.ProfilePhoto is null ? null : Convert.ToBase64String(row.ProfilePhoto))).ToArray(),
            workerCustomerAssignments.Select(row =>
                new RecoveryWorkerCustomerAssignment(row.WorkerId, row.CustomerId)).ToArray(),
            controllerWorkerAssignments.Select(row =>
                new RecoveryControllerWorkerAssignment(row.ControllerId, row.WorkerId)).ToArray(),
            entries.Select(row => new RecoveryEntry(row.Id, row.UserId, row.CustomerId, row.Date, row.Description,
                row.Hours, row.StartTime, row.EndTime, row.CalculatedHours, row.ExtraHours,
                new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc)), row.Version,
                row.WorkOrderId, row.IsNonBillable)).ToArray(),
            orders.Select(row => new RecoveryOrder(row.Id, row.CustomerId, row.Number, row.Task,
                row.EstimatedPrice, row.Approved, row.Active,
                new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc)), row.Version)).ToArray());
    }

    private static async Task SaveVerifiedPreRestoreBackupAsync(DataRecoveryBundle bundle,
        IReadOnlyCollection<AppUser> preservedAdmins, IConfiguration configuration, CancellationToken cancellationToken)
    {
        var directory = configuration["DataRecovery:BackupPath"];
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("Chybí DataRecovery:BackupPath pro bezpečnou zálohu před obnovou.");
        Directory.CreateDirectory(directory);

        var fileName = $"data-pre-restore-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}.zip";
        var path = Path.Combine(directory, fileName);
        var temporaryPath = $"{path}.tmp";
        var bytes = DataRecoveryBundleArchive.Write(bundle);
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, bytes, cancellationToken);
            var verified = DataRecoveryBundleArchive.Read(await File.ReadAllBytesAsync(temporaryPath, cancellationToken));
            DataRecoveryBundleArchive.Validate(verified, preservedAdmins);
            if (verified.Counts != bundle.Counts)
                throw new InvalidDataException("Počty řádků zálohy před obnovou se neshodují.");
            File.Move(temporaryPath, path);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static async Task<(IFormCollection? Form, string? Confirmation, string? Error)> ReadFormAsync(
        HttpRequest request)
    {
        if (!request.HasFormContentType)
            return (null, null, "Očekává se multipart/form-data se souborem ZIP.");
        try
        {
            var form = await request.ReadFormAsync();
            return (form, form["confirmation"].ToString(), null);
        }
        catch (InvalidDataException)
        {
            return (null, null, "Nahraný formulář není platný.");
        }
    }

    private static async Task<(byte[]? Bytes, string? Error)> ReadUploadAsync(HttpRequest request,
        IFormCollection? existingForm = null)
    {
        if (!request.HasFormContentType)
            return (null, "Očekává se multipart/form-data se souborem ZIP.");
        IFormCollection form;
        try
        {
            form = existingForm ?? await request.ReadFormAsync();
        }
        catch (InvalidDataException)
        {
            return (null, "Nahraný formulář není platný.");
        }
        if (form.Files.Count != 1 || form.Files[0].Length is 0 or > DataRecoveryBundleArchive.MaxBundleBytes)
            return (null, "Nahrajte jeden ZIP soubor do velikosti 64 MiB.");
        await using var input = form.Files[0].OpenReadStream();
        using var output = new MemoryStream();
        await input.CopyToAsync(output, request.HttpContext.RequestAborted);
        return output.Length <= DataRecoveryBundleArchive.MaxBundleBytes
            ? (output.ToArray(), null)
            : (null, "Nahrajte jeden ZIP soubor do velikosti 64 MiB.");
    }
}

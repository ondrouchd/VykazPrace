using System.Security.Claims;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace VykazPrace.Api;

public static class WorkEntries
{
    private static readonly Expression<Func<WorkEntry, EntryView>> EntryProjection = entry =>
        new EntryView(entry.Id, entry.UserId, entry.User.DisplayName, entry.CustomerId,
            entry.Customer.Name, entry.Customer.Alias, entry.Customer.Active, entry.Date,
            entry.Description, entry.Hours, entry.StartTime, entry.EndTime, entry.CalculatedHours,
            entry.ExtraHours, entry.Version, entry.WorkOrderId,
            entry.WorkOrder != null ? entry.WorkOrder.Number : null,
            entry.WorkOrder != null ? entry.WorkOrder.Task : null,
            entry.WorkOrder != null ? entry.WorkOrder.EstimatedPrice : null, entry.IsNonBillable);

    public static void MapWorkEntries(this WebApplication app)
    {
        var entries = app.MapGroup("/api/entries").RequireAuthorization();
        entries.MapGet("/", async (DateOnly? from, DateOnly? to, Guid? userId, Guid? customerId,
            int? page, string? dateDirection, bool? includeNonBillable, ClaimsPrincipal user, AppDb db, TimeProvider clock) =>
        {
            var today = Validation.Today(clock);
            var start = from ?? new DateOnly(today.Year, today.Month, 1);
            var end = to ?? new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));
            if (end < start || end.DayNumber - start.DayNumber > 366)
                return Validation.Error("Vyberte období do 367 dnů s koncem po začátku.");
            if (page is < 1 or > 100000) return Validation.Error("Neplatné číslo stránky.");
            if (dateDirection is not null and not "asc" and not "desc")
                return Validation.Error("Neplatný směr řazení data.");
            var actorId = user.UserId();
            var isSuperAdmin = user.IsInRole("SuperAdmin");
            var isController = user.IsInRole("Controller");
            var isWorker = user.IsInRole("Worker");
            if (!isSuperAdmin && !isController && !isWorker) return Results.Forbid();
            if (isWorker && userId.HasValue && userId != actorId) return Results.Forbid();
            if (isController && userId.HasValue &&
                !await db.ControllerWorkerAssignments.AnyAsync(assignment =>
                    assignment.ControllerId == actorId && assignment.WorkerId == userId.Value))
                return Results.Forbid();
            var query = db.Entries.AsNoTracking().Where(entry => entry.Date >= start && entry.Date <= end);
            if (includeNonBillable != true) query = query.Where(entry => !entry.IsNonBillable);
            Guid? owner = isSuperAdmin ? userId : isWorker ? actorId : userId;
            if (isController)
                query = query.Where(entry => db.ControllerWorkerAssignments.Any(assignment =>
                    assignment.ControllerId == actorId && assignment.WorkerId == entry.UserId));
            if (owner.HasValue) query = query.Where(entry => entry.UserId == owner);
            if (customerId.HasValue) query = query.Where(entry => entry.CustomerId == customerId);
            var count = await query.CountAsync();
            var totalHours = await query.SumAsync(entry => entry.IsNonBillable ? 0m : entry.Hours);
            var customerSummaries = await query
                .GroupBy(entry => new { entry.CustomerId, entry.Customer.Alias, entry.Customer.Name })
                .Select(group => new
                {
                    customerId = group.Key.CustomerId,
                    alias = group.Key.Alias,
                    name = group.Key.Name,
                    totalHours = group.Sum(entry => entry.IsNonBillable ? 0m : entry.Hours),
                    count = group.Count()
                })
                .OrderBy(summary => summary.alias)
                .ToListAsync();
            var ordered = dateDirection == "asc" ? query.OrderBy(entry => entry.Date) : query.OrderByDescending(entry => entry.Date);
            var items = await ordered.ThenBy(entry => entry.StartTime == null).ThenBy(entry => entry.StartTime)
                .ThenBy(entry => entry.CreatedAt).ThenBy(entry => entry.Id)
                // Stránkování je dočasně vypnuté a relevantní kód je ponechán níže pro budoucí použití.
                // .Skip(((page ?? 1) - 1) * 100).Take(100)
                .Select(EntryProjection).ToListAsync();
            var dailyWorkSummaries = DailyWorkSummaryCalculator.Calculate(await query
                .Select(entry => new DailyWorkEntry(entry.Date, entry.UserId, entry.User.DisplayName,
                    entry.IsNonBillable ? 0m : entry.Hours))
                .ToListAsync());
            return Results.Ok(new { items, count, totalHours, customerSummaries, dailyWorkSummaries,
                // Stránkování je dočasně vypnuté; page/pageSize lze zachovat pro budoucí UI.
                page = 1, pageSize = count });
        });
        entries.MapGet("/non-billable", async (ClaimsPrincipal user, AppDb db) =>
        {
            if (!user.IsInRole("Worker")) return Results.Forbid();
            var actorId = user.UserId();
            var items = await db.Entries.AsNoTracking()
                .Where(entry => entry.UserId == actorId && entry.IsNonBillable)
                .OrderByDescending(entry => entry.Date).ThenBy(entry => entry.StartTime)
                .ThenBy(entry => entry.CreatedAt).ThenBy(entry => entry.Id)
                .Select(EntryProjection).ToListAsync();
            return Results.Ok(items);
        });
        entries.MapGet("/description-suggestions", async (string? query, ClaimsPrincipal user, AppDb db, TimeProvider clock) =>
        {
            if (!user.IsInRole("Worker")) return Results.Forbid();
            var search = query?.Trim();
            if (search?.Length > 100) return Validation.Error("Hledaný popis může mít nejvýše 100 znaků.");

            var today = Validation.Today(clock);
            var recentEntries = db.Entries.AsNoTracking().Where(entry =>
                entry.UserId == user.UserId() && entry.Date >= today.AddDays(-30) && entry.Date <= today);
            if (!string.IsNullOrEmpty(search))
            {
                var escaped = search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                recentEntries = recentEntries.Where(entry =>
                    EF.Functions.ILike(entry.Description, $"%{escaped}%", "\\"));
            }

            var suggestions = await recentEntries.GroupBy(entry => entry.Description)
                .Select(group => new { description = group.Key, count = group.Count(), latestDate = group.Max(entry => entry.Date) })
                .OrderByDescending(group => group.count)
                .ThenByDescending(group => group.latestDate)
                .ThenBy(group => group.description)
                .Select(group => group.description)
                .Take(10)
                .ToListAsync();
            return Results.Ok(suggestions);
        });
        entries.MapPost("/", async (EntryInput input, ClaimsPrincipal user, AppDb db, TimeProvider clock, AuditLog audit) =>
        {
            if (!user.IsInRole("Worker")) return Results.Forbid();
            if (Validation.Entry(input, clock) is { } error) return Validation.Error(error);
            if (!await db.WorkerCustomerAssignments.AnyAsync(assignment =>
                    assignment.WorkerId == user.UserId() && assignment.CustomerId == input.CustomerId) ||
                !await db.Customers.AnyAsync(customer => customer.Id == input.CustomerId && customer.Active))
                return Validation.Error("Vyberte existujícího aktivního zákazníka.");
            if (input.WorkOrderId.HasValue)
            {
                var workOrder = await db.WorkOrders.SingleOrDefaultAsync(order => order.Id == input.WorkOrderId);
                if (workOrder is null || !workOrder.Active || !workOrder.Approved)
                    return Validation.Error("Vyberte existující schválenou a aktivní objednávku.");
                if (workOrder.CustomerId != input.CustomerId)
                    return Validation.Error("Vybraná objednávka patří jinému zákazníkovi.");
            }
            var entry = new WorkEntry
            {
                Id = Guid.NewGuid(), UserId = user.UserId(), CustomerId = input.CustomerId,
                WorkOrderId = input.WorkOrderId,
                Date = input.Date, Description = input.Description!.Trim(),
                IsNonBillable = input.IsNonBillable ?? false,
                StartTime = input.StartTime, EndTime = input.EndTime, ExtraHours = input.ExtraHours,
                CalculatedHours = Validation.CalculatedHours(input.StartTime!.Value, input.EndTime!.Value),
                Hours = Validation.CalculatedHours(input.StartTime.Value, input.EndTime.Value) + input.ExtraHours
            };
            db.Entries.Add(entry);
            await db.SaveChangesAsync();
            audit.Record("WorkEntryCreated", user.UserId(), entry.Id);
            return Results.Created($"/api/entries/{entry.Id}", new { entry.Id });
        });
        entries.MapPut("/{id:guid}", async (Guid id, EntryInput input, ClaimsPrincipal user, AppDb db, TimeProvider clock, AuditLog audit) =>
        {
            var isWorker = user.IsInRole("Worker");
            if (!isWorker) return Results.Forbid();
            if (Validation.Entry(input, clock) is { } error) return Validation.Error(error);
            var entryQuery = db.Entries.Where(entry => entry.Id == id);
            entryQuery = entryQuery.Where(entry => entry.UserId == user.UserId());
            var entry = await entryQuery.SingleOrDefaultAsync();
            if (entry is null) return Results.NotFound();
            if (input.Version != entry.Version)
                return Validation.Error("Záznam byl mezitím změněn. Obnovte přehled.", 409);
            var sameCustomer = input.CustomerId == entry.CustomerId;
            var assignedCustomer = await db.WorkerCustomerAssignments.AnyAsync(assignment =>
                assignment.WorkerId == entry.UserId && assignment.CustomerId == input.CustomerId);
            if (!sameCustomer && !assignedCustomer ||
                !await db.Customers.AnyAsync(customer => customer.Id == input.CustomerId &&
                    (customer.Active || sameCustomer)))
                return Validation.Error("Vyberte přiřazeného aktivního zákazníka. Původního lze ponechat.");
            var workOrderId = input.WorkOrderId ?? entry.WorkOrderId;
            if (workOrderId.HasValue)
            {
                var workOrder = await db.WorkOrders.SingleOrDefaultAsync(order => order.Id == workOrderId);
                if (workOrder is null || (workOrderId != entry.WorkOrderId &&
                    (!workOrder.Active || !workOrder.Approved)))
                    return Validation.Error("Vyberte existující schválenou a aktivní objednávku.");
                if (workOrder.CustomerId != input.CustomerId)
                    return Validation.Error("Vybraná objednávka patří jinému zákazníkovi.");
            }
            entry.Date = input.Date;
            entry.CustomerId = input.CustomerId;
            entry.WorkOrderId = workOrderId;
            entry.Description = input.Description!.Trim();
            entry.IsNonBillable = input.IsNonBillable ?? entry.IsNonBillable;
            var timeChanged = entry.StartTime != input.StartTime || entry.EndTime != input.EndTime;
            var extraChanged = entry.ExtraHours != input.ExtraHours;
            entry.ExtraHours = input.ExtraHours;
            if (timeChanged || extraChanged)
            {
                entry.StartTime = input.StartTime;
                entry.EndTime = input.EndTime;
                if (input.StartTime is { } start && input.EndTime is { } end)
                {
                    entry.CalculatedHours = Validation.CalculatedHours(start, end);
                    entry.Hours = entry.CalculatedHours.Value + entry.ExtraHours;
                }
            }
            entry.Version = Guid.NewGuid();
            await db.SaveChangesAsync();
            audit.Record("WorkEntryUpdated", user.UserId(), entry.Id);
            return Results.NoContent();
        });
        entries.MapPut("/{id:guid}/controller-time", async (Guid id, ControllerTimeUpdateInput input,
            ClaimsPrincipal user, AppDb db, AuditLog audit) =>
        {
            if (!user.IsInRole("Controller")) return Results.Forbid();
            if (Validation.ControllerTimeUpdate(input) is { } error) return Validation.Error(error);
            var entry = await db.Entries.SingleOrDefaultAsync(item => item.Id == id &&
                db.ControllerWorkerAssignments.Any(assignment =>
                    assignment.ControllerId == user.UserId() && assignment.WorkerId == item.UserId));
            if (entry is null) return Results.NotFound();
            if (input.Version != entry.Version)
                return Validation.Error("Záznam byl mezitím změněn. Obnovte přehled.", 409);
            var calculatedHours = Validation.CalculatedHours(input.StartTime!.Value, input.EndTime!.Value);
            if (calculatedHours + entry.ExtraHours > 24)
                return Validation.Error("Součet odpracovaných a extra hodin nesmí překročit 24 hodin.");
            entry.StartTime = input.StartTime;
            entry.EndTime = input.EndTime;
            entry.CalculatedHours = calculatedHours;
            entry.Hours = entry.CalculatedHours.Value + entry.ExtraHours;
            entry.Version = Guid.NewGuid();
            await db.SaveChangesAsync();
            audit.Record("WorkEntryTimesAdjustedByController", user.UserId(), entry.Id);
            return Results.NoContent();
        });
        entries.MapPut("/{id:guid}/extra", async (Guid id, ControllerExtraUpdateInput input,
            ClaimsPrincipal user, AppDb db, AuditLog audit) =>
        {
            var isWorker = user.IsInRole("Worker");
            var isController = user.IsInRole("Controller");
            if (!isWorker && !isController) return Results.Forbid();
            var entry = await db.Entries.SingleOrDefaultAsync(item => item.Id == id &&
                (isWorker
                    ? item.UserId == user.UserId()
                    : db.ControllerWorkerAssignments.Any(assignment =>
                        assignment.ControllerId == user.UserId() && assignment.WorkerId == item.UserId)));
            if (entry is null) return Results.NotFound();
            if (input.Version != entry.Version)
                return Validation.Error("Záznam byl mezitím změněn. Obnovte přehled.", 409);
            if (Validation.ControllerExtraUpdate(entry.Hours, entry.ExtraHours, input.ExtraHours) is { } error)
                return Validation.Error(error);
            entry.Hours = entry.Hours - entry.ExtraHours + input.ExtraHours;
            entry.ExtraHours = input.ExtraHours;
            entry.Version = Guid.NewGuid();
            await db.SaveChangesAsync();
            audit.Record("WorkEntryExtraAdjusted", user.UserId(), entry.Id);
            return Results.NoContent();
        });
        entries.MapPut("/{id:guid}/hours", async (Guid id, HoursCorrectionInput input,
            ClaimsPrincipal user, AppDb db, AuditLog audit) =>
        {
            var isWorker = user.IsInRole("Worker");
            if (!isWorker) return Results.Forbid();
            if (Validation.CorrectedHours(input.Hours) is { } error) return Validation.Error(error);
            var entryQuery = db.Entries.Where(entry => entry.Id == id);
            entryQuery = entryQuery.Where(entry => entry.UserId == user.UserId());
            var entry = await entryQuery.SingleOrDefaultAsync();
            if (entry is null) return Results.NotFound();
            if (input.Version != entry.Version)
                return Validation.Error("Záznam byl mezitím změněn. Obnovte přehled.", 409);
            entry.Hours = input.Hours;
            entry.Version = Guid.NewGuid();
            await db.SaveChangesAsync();
            audit.Record("WorkEntryHoursAdjusted", user.UserId(), entry.Id);
            return Results.NoContent();
        });
        entries.MapDelete("/{id:guid}", async (Guid id, Guid version, ClaimsPrincipal user, AppDb db, AuditLog audit) =>
        {
            if (!user.IsInRole("Worker")) return Results.Forbid();
            var entry = await db.Entries.SingleOrDefaultAsync(entry => entry.Id == id && entry.UserId == user.UserId());
            if (entry is null) return Results.NotFound();
            if (version != entry.Version) return Validation.Error("Záznam byl mezitím změněn. Obnovte přehled.", 409);
            db.Entries.Remove(entry);
            await db.SaveChangesAsync();
            audit.Record("WorkEntryDeleted", user.UserId(), entry.Id);
            return Results.NoContent();
        });
    }
}

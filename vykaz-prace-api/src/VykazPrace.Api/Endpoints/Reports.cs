using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace VykazPrace.Api;

public static class Reports
{
    public static void MapReports(this WebApplication app)
    {
        app.MapGet("/api/reports/monthly.{format}", async (string format, int year, int month, Guid? userId, Guid? customerId,
            ClaimsPrincipal user, AppDb db, AuditLog audit) =>
        {
            if (format is not ("pdf" or "rtf")) return Results.NotFound();
            if (year is < 2000 or > 2100 || month is < 1 or > 12)
                return Validation.Error("Zadejte rok 2000–2100 a měsíc 1–12.");
            var isSuperAdmin = user.IsInRole("SuperAdmin");
            var isController = user.IsInRole("Controller");
            var isWorker = user.IsInRole("Worker");
            if (!isSuperAdmin && !isController && !isWorker) return Results.Forbid();
            if (isWorker && userId.HasValue && userId != user.UserId())
                return Results.Forbid();
            if (isController && !userId.HasValue)
                return Validation.Error("Vyberte přiřazeného pracovníka pro export.");
            if (isController && !await db.ControllerWorkerAssignments.AnyAsync(assignment =>
                    assignment.ControllerId == user.UserId() && assignment.WorkerId == userId!.Value))
                return Results.Forbid();
            var owner = isController ? userId!.Value : isSuperAdmin ? userId ?? user.UserId() : user.UserId();
            var worker = await db.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == owner);
            if (worker is null) return Results.NotFound();
            var start = new DateOnly(year, month, 1);
            var end = start.AddMonths(1);
            var query = db.Entries.AsNoTracking().Where(entry =>
                entry.UserId == owner && entry.Date >= start && entry.Date < end && !entry.IsNonBillable);
            var customerSuffix = "";
            string? customerName = null;
            if (customerId.HasValue)
            {
                var customer = await db.Customers.AsNoTracking()
                    .SingleOrDefaultAsync(candidate => candidate.Id == customerId.Value);
                if (customer is null) return Results.NotFound();
                query = query.Where(entry => entry.CustomerId == customerId.Value);
                customerSuffix = $"-{customer.Alias}";
                customerName = customer.OfficialName ?? customer.Name;
            }
            var rows = await query.OrderBy(entry => entry.Date).ThenBy(entry => entry.CreatedAt)
                .Select(entry => new ReportRow(entry.Date, entry.UserId, entry.CustomerId, entry.Customer.Alias,
                    entry.Customer.Name, entry.Description, entry.Hours, entry.Customer.OfficialName))
                .ToListAsync();
            if (customerId.HasValue && rows.Count == 0) return Results.NotFound();
            var reportCustomers = rows.DistinctBy(row => row.CustomerId).Take(2).ToArray();
            customerName ??= reportCustomers.Length switch
            {
                0 => "Zákazníci dle výkazu",
                1 => reportCustomers[0].OfficialName ?? reportCustomers[0].CustomerName,
                _ => "Více zákazníků"
            };
            var bytes = format == "pdf"
                ? MonthlyPdf.Create(customerName, worker.DisplayName, start, rows)
                : MonthlyPdf.CreateRtf(customerName, worker.DisplayName, start, rows);
            audit.Report(user.UserId(), owner, year, month, rows.Count);
            return Results.File(bytes, format == "pdf" ? "application/pdf" : "application/rtf",
                $"vykaz-{worker.Username}-{year}-{month:00}{customerSuffix}.{format}");
        }).RequireAuthorization();

        app.MapGet("/api/reports/tasks.{format}", async (string format, DateOnly from, DateOnly to,
            Guid? userId, Guid? customerId, Guid? workOrderId, ClaimsPrincipal user, AppDb db,
            TimeProvider clock, AuditLog audit) =>
        {
            if (format is not ("pdf" or "rtf")) return Results.NotFound();
            if (from.Year is < 2000 or > 2100 || to.Year is < 2000 or > 2100 ||
                to < from || to.DayNumber - from.DayNumber > 366 || to > Validation.Today(clock))
                return Validation.Error(
                    "Zadejte období do 367 dnů s koncem po začátku, v letech 2000–2100 a nejpozději dnes.");
            var isSuperAdmin = user.IsInRole("SuperAdmin");
            var isController = user.IsInRole("Controller");
            var isWorker = user.IsInRole("Worker");
            if (!isSuperAdmin && !isController && !isWorker) return Results.Forbid();
            if (isWorker && userId.HasValue && userId != user.UserId()) return Results.Forbid();
            if (isController && !userId.HasValue)
                return Validation.Error("Vyberte přiřazeného pracovníka pro export.");
            if (isController && !await db.ControllerWorkerAssignments.AnyAsync(assignment =>
                    assignment.ControllerId == user.UserId() && assignment.WorkerId == userId!.Value))
                return Results.Forbid();
            var owner = isController ? userId!.Value : isSuperAdmin ? userId ?? user.UserId() : user.UserId();
            var worker = await db.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == owner);
            if (worker is null) return Results.NotFound();

            string client = "Zákazníci dle výkazu";
            string customerSuffix = "";
            var query = db.Entries.AsNoTracking().Where(entry =>
                entry.UserId == owner && entry.Date >= from && entry.Date <= to && !entry.IsNonBillable);
            if (customerId.HasValue)
            {
                var customer = await db.Customers.AsNoTracking()
                    .SingleOrDefaultAsync(candidate => candidate.Id == customerId.Value);
                if (customer is null) return Results.NotFound();
                client = customer.OfficialName ?? customer.Name;
                customerSuffix = $"-{customer.Alias}";
                query = query.Where(entry => entry.CustomerId == customerId.Value);
            }
            if (workOrderId.HasValue) query = query.Where(entry => entry.WorkOrderId == workOrderId);
            var rows = await query.OrderBy(entry => entry.Date).ThenBy(entry => entry.StartTime)
                .ThenBy(entry => entry.CreatedAt)
                .Select(entry => new TaskReportRow(entry.Date, entry.StartTime, entry.EndTime,
                    entry.Customer.Alias,
                    entry.WorkOrder != null ? entry.WorkOrder.Number : null,
                    entry.WorkOrder != null ? entry.WorkOrder.Task : entry.Description,
                    entry.Description, entry.Hours,
                    entry.WorkOrder != null ? entry.WorkOrder.EstimatedPrice : null,
                    entry.WorkOrderId))
                .ToListAsync();
            if (customerId.HasValue && rows.Count == 0) return Results.NotFound();
            var bytes = format == "pdf"
                ? TaskReportPdf.Create(client, worker.DisplayName, from, to, rows, customerId.HasValue)
                : TaskReportPdf.CreateRtf(client, worker.DisplayName, from, to, rows, customerId.HasValue);
            audit.RangeReport(user.UserId(), owner, from, to, rows.Count);
            return Results.File(bytes, format == "pdf" ? "application/pdf" : "application/rtf",
                $"vykaz-ukoly-{worker.Username}-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}{customerSuffix}.{format}");
        }).RequireAuthorization();
    }
}

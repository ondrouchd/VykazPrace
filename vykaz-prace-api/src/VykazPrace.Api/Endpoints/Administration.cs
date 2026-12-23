using Microsoft.AspNetCore.Identity;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace VykazPrace.Api;

public static class Administration
{
    public static void MapAdministration(this WebApplication app)
    {
        app.MapGet("/api/customers", async (bool? includeInactive, ClaimsPrincipal principal, AppDb db) =>
        {
            var query = db.Customers.AsNoTracking();
            if (principal.IsInRole("Worker"))
            {
                var workerId = principal.UserId();
                query = query.Where(customer =>
                    db.WorkerCustomerAssignments.Any(assignment =>
                        assignment.WorkerId == workerId && assignment.CustomerId == customer.Id));
            }
            else if (principal.IsInRole("Controller"))
            {
                var controllerId = principal.UserId();
                query = query.Where(customer =>
                    db.ControllerWorkerAssignments.Any(controller =>
                        controller.ControllerId == controllerId &&
                        db.WorkerCustomerAssignments.Any(project =>
                            project.WorkerId == controller.WorkerId && project.CustomerId == customer.Id)) ||
                    db.Entries.Any(entry => entry.CustomerId == customer.Id &&
                        db.ControllerWorkerAssignments.Any(controller =>
                            controller.ControllerId == controllerId && controller.WorkerId == entry.UserId)));
            }
            else if (!principal.IsInRole("SuperAdmin")) return Results.Forbid();
            if (includeInactive != true) query = query.Where(customer => customer.Active);
            return Results.Ok(await query.OrderBy(customer => customer.Name).ToListAsync());
        }).RequireAuthorization();

        app.MapGet("/api/orders", async (bool? includeInactive, ClaimsPrincipal principal, AppDb db) =>
        {
            IQueryable<WorkOrder> query = db.WorkOrders.AsNoTracking().Include(order => order.Customer);
            if (principal.IsInRole("Worker"))
            {
                var workerId = principal.UserId();
                query = query.Where(order => db.WorkerCustomerAssignments.Any(assignment =>
                    assignment.WorkerId == workerId && assignment.CustomerId == order.CustomerId));
            }
            else if (principal.IsInRole("Controller"))
            {
                var controllerId = principal.UserId();
                query = query.Where(order =>
                    db.ControllerWorkerAssignments.Any(controller =>
                        controller.ControllerId == controllerId &&
                        db.WorkerCustomerAssignments.Any(assignment =>
                            assignment.WorkerId == controller.WorkerId &&
                            assignment.CustomerId == order.CustomerId)));
            }
            else if (!principal.IsInRole("SuperAdmin")) return Results.Forbid();
            if (includeInactive != true || !principal.IsInRole("SuperAdmin"))
                query = query.Where(order => order.Active && order.Approved && order.Customer.Active);
            var orders = await query.OrderBy(order => order.Number).ThenBy(order => order.Task).ToListAsync();
            return Results.Ok(orders.Select(WorkOrderView.From));
        }).RequireAuthorization();
        app.MapGet("/api/orders/{id:guid}", async (Guid id, ClaimsPrincipal principal, AppDb db) =>
        {
            var order = await db.WorkOrders.AsNoTracking().Include(item => item.Customer)
                .SingleOrDefaultAsync(item => item.Id == id);
            if (order is null) return Results.NotFound();
            if (principal.IsInRole("SuperAdmin")) return Results.Ok(WorkOrderView.From(order));
            if (!order.Active || !order.Approved || !order.Customer.Active) return Results.NotFound();
            var allowed = principal.IsInRole("Worker")
                ? await db.WorkerCustomerAssignments.AnyAsync(assignment =>
                    assignment.WorkerId == principal.UserId() && assignment.CustomerId == order.CustomerId)
                : principal.IsInRole("Controller") &&
                  await db.ControllerWorkerAssignments.AnyAsync(controller =>
                      controller.ControllerId == principal.UserId() &&
                      db.WorkerCustomerAssignments.Any(assignment =>
                          assignment.WorkerId == controller.WorkerId &&
                          assignment.CustomerId == order.CustomerId));
            return allowed ? Results.Ok(WorkOrderView.From(order)) : Results.NotFound();
        }).RequireAuthorization();

        var admin = app.MapGroup("/api/admin").RequireAuthorization("SuperAdmin");
        admin.MapPost("/orders", async (WorkOrderInput input, AppDb db, ClaimsPrincipal actor, AuditLog audit) =>
        {
            if (Validation.WorkOrder(input) is { } error) return Validation.Error(error);
            var customer = await db.Customers.SingleOrDefaultAsync(candidate =>
                candidate.Id == input.CustomerId && candidate.Active);
            if (customer is null)
                return Validation.Error("Vyberte existujícího aktivního zákazníka.");
            var order = new WorkOrder
            {
                Id = Guid.NewGuid(), CustomerId = customer.Id, Customer = customer,
                Number = input.Number!.Trim(), Task = input.Task!.Trim(),
                EstimatedPrice = input.EstimatedPrice, Approved = input.Approved, Active = input.Active
            };
            db.WorkOrders.Add(order);
            await db.SaveChangesAsync();
            audit.Record(order.Approved ? "WorkOrderCreatedApproved" : "WorkOrderCreated", actor.UserId(), order.Id);
            return Results.Created($"/api/orders/{order.Id}", WorkOrderView.From(order));
        });
        admin.MapPut("/orders/{id:guid}", async (Guid id, WorkOrderInput input, AppDb db,
            ClaimsPrincipal actor, AuditLog audit) =>
        {
            if (Validation.WorkOrder(input) is { } error) return Validation.Error(error);
            var order = await db.WorkOrders.Include(item => item.Customer).SingleOrDefaultAsync(item => item.Id == id);
            if (order is null) return Results.NotFound();
            if (input.Version != order.Version)
                return Validation.Error("Objednávka byla mezitím změněna. Obnovte přehled.", 409);
            if (input.CustomerId != order.CustomerId &&
                await db.Entries.AnyAsync(entry => entry.WorkOrderId == order.Id))
                return Validation.Error("Zákazníka objednávky s existující historií nelze změnit.");
            var customer = await db.Customers.SingleOrDefaultAsync(candidate => candidate.Id == input.CustomerId);
            if (customer is null || (!customer.Active && customer.Id != order.CustomerId))
                return Validation.Error("Vyberte aktivního zákazníka. Původního neaktivního zákazníka lze ponechat.");
            order.CustomerId = customer.Id;
            order.Customer = customer;
            order.Number = input.Number!.Trim();
            order.Task = input.Task!.Trim();
            order.EstimatedPrice = input.EstimatedPrice;
            order.Approved = input.Approved;
            order.Active = input.Active;
            order.Version = Guid.NewGuid();
            await db.SaveChangesAsync();
            audit.Record(input.Approved ? "WorkOrderUpdatedApproved" : "WorkOrderUpdated", actor.UserId(), order.Id);
            return Results.Ok(WorkOrderView.From(order));
        });
        admin.MapPost("/customers", async (CustomerInput input, AppDb db, ClaimsPrincipal actor, AuditLog audit) =>
        {
            if (Validation.Customer(input) is { } error) return Validation.Error(error);
            var customer = new Customer
            {
                Id = Guid.NewGuid(), Name = input.Name!.Trim(),
                OfficialName = string.IsNullOrWhiteSpace(input.OfficialName) ? null : input.OfficialName.Trim(),
                Alias = input.Alias!.Trim().ToUpperInvariant(), Active = input.Active
            };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            audit.Record("CustomerCreated", actor.UserId(), customer.Id);
            return Results.Created($"/api/customers/{customer.Id}", customer);
        });
        admin.MapPut("/customers/{id:guid}", async (Guid id, CustomerInput input, AppDb db, ClaimsPrincipal actor, AuditLog audit) =>
        {
            if (Validation.Customer(input) is { } error) return Validation.Error(error);
            var customer = await db.Customers.FindAsync(id);
            if (customer is null) return Results.NotFound();
            customer.Name = input.Name!.Trim();
            customer.OfficialName = string.IsNullOrWhiteSpace(input.OfficialName) ? null : input.OfficialName.Trim();
            customer.Alias = input.Alias!.Trim().ToUpperInvariant();
            customer.Active = input.Active;
            await db.SaveChangesAsync();
            audit.Record(input.Active ? "CustomerUpdatedActive" : "CustomerDeactivated", actor.UserId(), customer.Id);
            return Results.Ok(customer);
        });
        admin.MapGet("/users", async (string? role, AppDb db) =>
        {
            var query = db.Users.AsNoTracking().Where(user => user.Role != "SuperAdmin");
            if (role is not null)
            {
                if (role is not ("Worker" or "Controller")) return Validation.Error("Neplatná role.");
                query = query.Where(user => user.Role == role);
            }
            return Results.Ok(await query.OrderBy(user => user.DisplayName)
                .Select(user => new UserView(user.Id, user.Username, user.DisplayName, user.Role, user.Active)).ToListAsync());
        });
        admin.MapPost("/users", async (UserInput input, AppDb db, IPasswordHasher<AppUser> hasher, ClaimsPrincipal actor, AuditLog audit) =>
        {
            var username = input.Username?.Trim().ToLowerInvariant();
            if (username is null || !Validation.UsernamePattern().IsMatch(username))
                return Validation.Error("Uživatelské jméno musí mít 3–100 znaků a-z, 0-9, tečky, pomlčky nebo podtržítka.");
            if (string.IsNullOrWhiteSpace(input.DisplayName) || input.DisplayName.Trim().Length > 200)
                return Validation.Error("Vyplňte jméno pracovníka (nejvýše 200 znaků).");
            if (Validation.Password(input.Password) is { } error) return Validation.Error(error);
            var role = input.Role?.Trim();
            if (role is not ("Worker" or "Controller"))
                return Validation.Error("Účet musí mít roli Worker nebo Controller.");
            var user = new AppUser
            {
                Id = Guid.NewGuid(), Username = username, DisplayName = input.DisplayName.Trim(), Role = role
            };
            user.PasswordHash = hasher.HashPassword(user, input.Password!);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            audit.Record(role == "Controller" ? "ControllerCreated" : "WorkerCreated", actor.UserId(), user.Id);
            return Results.Created($"/api/admin/users/{user.Id}", UserView.From(user));
        });
        admin.MapPut("/users/{id:guid}/active", async (Guid id, ActiveInput input, AppDb db, ClaimsPrincipal actor, AuditLog audit) =>
        {
            var user = await db.Users.FindAsync(id);
            if (user is null) return Results.NotFound();
            if (user.Role == "SuperAdmin") return Results.Forbid();
            user.Active = input.Active;
            user.SecurityStamp = Guid.NewGuid();
            await db.SaveChangesAsync();
            audit.Record(input.Active ? "WorkerActivated" : "WorkerDeactivated", actor.UserId(), user.Id);
            return Results.NoContent();
        });
        admin.MapPost("/users/{id:guid}/password", async (Guid id, ResetPasswordInput input, AppDb db,
            IPasswordHasher<AppUser> hasher, ClaimsPrincipal actor, AuditLog audit) =>
        {
            if (Validation.Password(input.Password) is { } error) return Validation.Error(error);
            var user = await db.Users.FindAsync(id);
            if (user is null) return Results.NotFound();
            if (user.Role == "SuperAdmin") return Results.Forbid();
            user.PasswordHash = hasher.HashPassword(user, input.Password!);
            user.SecurityStamp = Guid.NewGuid();
            await db.SaveChangesAsync();
            audit.Record("WorkerPasswordReset", actor.UserId(), user.Id);
            return Results.NoContent();
        });

        admin.MapGet("/workers/{id:guid}/customers", async (Guid id, AppDb db) =>
        {
            if (!await db.Users.AnyAsync(user => user.Id == id && user.Role == "Worker"))
                return Results.NotFound();
            return Results.Ok(await db.WorkerCustomerAssignments.AsNoTracking()
                .Where(assignment => assignment.WorkerId == id)
                .Select(assignment => assignment.CustomerId).ToListAsync());
        });
        admin.MapPut("/workers/{id:guid}/customers", async (Guid id, CustomerAssignmentsInput input, AppDb db,
            ClaimsPrincipal actor, AuditLog audit) =>
        {
            if (!await db.Users.AnyAsync(user => user.Id == id && user.Role == "Worker"))
                return Results.NotFound();
            var ids = input.CustomerIds;
            if (ids is null || ids.Length > 500 || ids.Distinct().Count() != ids.Length)
                return Validation.Error("Vyberte platný seznam zákazníků.");
            var existingIds = await db.WorkerCustomerAssignments.Where(assignment => assignment.WorkerId == id)
                .Select(assignment => assignment.CustomerId).ToListAsync();
            if (await db.Customers.CountAsync(customer => ids.Contains(customer.Id) &&
                    (customer.Active || existingIds.Contains(customer.Id))) != ids.Length)
                return Validation.Error("Přiřadit lze pouze existující aktivní zákazníky.");
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.WorkerCustomerAssignments.RemoveRange(await db.WorkerCustomerAssignments
                .Where(assignment => assignment.WorkerId == id).ToListAsync());
            db.WorkerCustomerAssignments.AddRange(ids.Select(customerId =>
                new WorkerCustomerAssignment { WorkerId = id, CustomerId = customerId }));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            audit.Record("WorkerCustomersAssigned", actor.UserId(), id);
            return Results.NoContent();
        });
        admin.MapGet("/controllers/{id:guid}/workers", async (Guid id, AppDb db) =>
        {
            if (!await db.Users.AnyAsync(user => user.Id == id && user.Role == "Controller"))
                return Results.NotFound();
            return Results.Ok(await db.ControllerWorkerAssignments.AsNoTracking()
                .Where(assignment => assignment.ControllerId == id)
                .Select(assignment => assignment.WorkerId).ToListAsync());
        });
        admin.MapPut("/controllers/{id:guid}/workers", async (Guid id, WorkerAssignmentsInput input, AppDb db,
            ClaimsPrincipal actor, AuditLog audit) =>
        {
            if (!await db.Users.AnyAsync(user => user.Id == id && user.Role == "Controller"))
                return Results.NotFound();
            var ids = input.WorkerIds;
            if (ids is null || ids.Length > 500 || ids.Distinct().Count() != ids.Length)
                return Validation.Error("Vyberte platný seznam pracovníků.");
            if (await db.Users.CountAsync(user => user.Role == "Worker" && ids.Contains(user.Id)) != ids.Length)
                return Validation.Error("Přiřadit lze pouze existující pracovníky.");
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.ControllerWorkerAssignments.RemoveRange(await db.ControllerWorkerAssignments
                .Where(assignment => assignment.ControllerId == id).ToListAsync());
            db.ControllerWorkerAssignments.AddRange(ids.Select(workerId =>
                new ControllerWorkerAssignment { ControllerId = id, WorkerId = workerId }));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            audit.Record("ControllerWorkersAssigned", actor.UserId(), id);
            return Results.NoContent();
        });

        app.MapGet("/api/controller/workers", async (ClaimsPrincipal actor, AppDb db) =>
            Results.Ok(await db.ControllerWorkerAssignments.AsNoTracking()
                .Where(assignment => assignment.ControllerId == actor.UserId())
                .Join(db.Users.AsNoTracking(), assignment => assignment.WorkerId, worker => worker.Id,
                    (_, worker) => worker)
                .OrderBy(worker => worker.DisplayName)
                .Select(worker => new UserView(worker.Id, worker.Username, worker.DisplayName, worker.Role, worker.Active))
                .ToListAsync()))
            .RequireAuthorization("Controller");
    }
}

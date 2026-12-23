using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using VykazPrace.Api;

namespace VykazPrace.Tests;

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class RoleMigrationTests
{
    [Fact]
    public async Task RoleMigration_DowngradesExistingUsersAndPreservesWorkEntries()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<AppDb>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options;
        await using var db = new AppDb(options);
        await db.Database.MigrateAsync("20261111141435_AddExtraHours");

        var formerAdmin = new AppUser
        {
            Id = Guid.NewGuid(), Username = "former-admin", DisplayName = "Former admin",
            PasswordHash = "password-hash", Role = "admin"
        };
        var worker = new AppUser
        {
            Id = Guid.NewGuid(), Username = "legacy-worker", DisplayName = "Legacy worker",
            PasswordHash = "password-hash", Role = "worker"
        };
        var customer = new Customer { Id = Guid.NewGuid(), Name = "Existing customer", Alias = "OLD" };
        var entry = new WorkEntry
        {
            Id = Guid.NewGuid(), UserId = worker.Id, CustomerId = customer.Id,
            Date = new DateOnly(2024, 2, 20), Description = "Existing work", Hours = 4m
        };
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" ("Id", "Username", "DisplayName", "PasswordHash", "Role", "Active", "SecurityStamp")
            VALUES ({formerAdmin.Id}, {formerAdmin.Username}, {formerAdmin.DisplayName}, {formerAdmin.PasswordHash},
                    {formerAdmin.Role}, {formerAdmin.Active}, {formerAdmin.SecurityStamp});
            INSERT INTO "Users" ("Id", "Username", "DisplayName", "PasswordHash", "Role", "Active", "SecurityStamp")
            VALUES ({worker.Id}, {worker.Username}, {worker.DisplayName}, {worker.PasswordHash},
                    {worker.Role}, {worker.Active}, {worker.SecurityStamp});
            INSERT INTO "Customers" ("Id", "Name", "Alias", "Active")
            VALUES ({customer.Id}, {customer.Name}, {customer.Alias}, {customer.Active});
            INSERT INTO "Entries" ("Id", "UserId", "CustomerId", "Date", "Description", "Hours", "CreatedAt",
                                   "Version", "ExtraHours", "CalculatedHours", "StartTime", "EndTime")
            VALUES ({entry.Id}, {entry.UserId}, {entry.CustomerId}, {entry.Date}, {entry.Description}, {entry.Hours},
                    {DateTime.UtcNow}, {entry.Version}, {entry.ExtraHours}, {entry.CalculatedHours},
                    {entry.StartTime}, {entry.EndTime});
            """);

        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();

        var migratedRoles = await db.Users.AsNoTracking().ToDictionaryAsync(user => user.Username, user => user.Role);
        Assert.Equal("Worker", migratedRoles["former-admin"]);
        Assert.Equal("Worker", migratedRoles["legacy-worker"]);
        var preservedEntry = await db.Entries.AsNoTracking().SingleAsync(item => item.Id == entry.Id);
        Assert.Equal("Existing work", preservedEntry.Description);
        Assert.Equal(4m, preservedEntry.Hours);
        Assert.Equal(0m, preservedEntry.ExtraHours);
        Assert.Empty(await db.WorkerCustomerAssignments.ToListAsync());
        Assert.Empty(await db.ControllerWorkerAssignments.ToListAsync());
    }
}

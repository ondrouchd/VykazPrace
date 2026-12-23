using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using VykazPrace.Api;

namespace VykazPrace.Tests;

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class NonBillableMigrationTests
{
    [Fact]
    public async Task MigrationPreservesExistingEntryAndDefaultsToBillable()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<AppDb>().UseNpgsql(postgres.GetConnectionString()).Options;
        await using var db = new AppDb(options);
        await db.Database.MigrateAsync("20261217060632_AddWorkOrders");
        var user = new AppUser { Id = Guid.NewGuid(), Username = "worker", DisplayName = "Worker", PasswordHash = "hash" };
        var customer = new Customer { Id = Guid.NewGuid(), Name = "Customer", Alias = "T" };
        var entry = new WorkEntry
        {
            Id = Guid.NewGuid(), UserId = user.Id, CustomerId = customer.Id,
            Date = new DateOnly(2024, 2, 20), Description = "Existing work", Hours = 4m
        };
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
            VALUES ('20261223154804_RestoreEntryTimeFields', '10.0.0');
            INSERT INTO "Users" ("Id", "Username", "DisplayName", "PasswordHash", "Role", "Active", "SecurityStamp")
            VALUES ({user.Id}, {user.Username}, {user.DisplayName}, {user.PasswordHash}, {user.Role},
                    {user.Active}, {user.SecurityStamp});
            INSERT INTO "Customers" ("Id", "Name", "Alias", "Active")
            VALUES ({customer.Id}, {customer.Name}, {customer.Alias}, {customer.Active});
            INSERT INTO "Entries" ("Id", "UserId", "CustomerId", "Date", "Description", "Hours", "CreatedAt",
                                   "Version", "ExtraHours", "CalculatedHours", "StartTime", "EndTime")
            VALUES ({entry.Id}, {entry.UserId}, {entry.CustomerId}, {entry.Date}, {entry.Description}, {entry.Hours},
                    {DateTime.UtcNow}, {entry.Version}, {entry.ExtraHours}, {entry.CalculatedHours},
                    {entry.StartTime}, {entry.EndTime});
            """);
        var before = await db.Database.SqlQueryRaw<string>(
            """SELECT to_jsonb(e)::text AS "Value" FROM "Entries" e""").SingleAsync();

        await db.Database.MigrateAsync();

        var after = await db.Database.SqlQueryRaw<string>(
            """SELECT (to_jsonb(e) - 'IsNonBillable')::text AS "Value" FROM "Entries" e""").SingleAsync();
        Assert.Equal(before, after);
        Assert.False((await db.Entries.AsNoTracking().SingleAsync()).IsNonBillable);
    }
}

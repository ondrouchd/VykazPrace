using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VykazPrace.Api;

namespace VykazPrace.Tests;

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class PaginationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task PaginationDisabled_ReturnsEveryEntryExactlyOnceAndTotalsAcrossAllPages()
    {
        using var admin = factory.CreateClient();
        var csrf = await admin.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        login.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        login.Content = JsonContent.Create(new { username = "admin", password = ApiFactory.Password });
        (await admin.SendAsync(login)).EnsureSuccessStatusCode();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var owner = new AppUser
        {
            Id = Guid.NewGuid(), Username = "pagination-worker", DisplayName = "Pagination worker", Role = "Worker"
        };
        owner.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>()
            .HashPassword(owner, ApiFactory.Password);
        var customer = new Customer { Id = Guid.NewGuid(), Name = "Stránkování", Alias = "PAGE" };
        db.Users.Add(owner);
        db.Customers.Add(customer);
        db.WorkerCustomerAssignments.Add(new WorkerCustomerAssignment { WorkerId = owner.Id, CustomerId = customer.Id });
        db.Entries.AddRange(Enumerable.Range(0, 105).Select(index => new WorkEntry
        {
            Id = Guid.NewGuid(), UserId = owner.Id, CustomerId = customer.Id,
            Date = new DateOnly(2023, 1, index % 28 + 1), Description = $"Položka {index}", Hours = 0.25m
        }));
        await db.SaveChangesAsync();
        var path = $"/api/entries/?from=2023-01-01&to=2023-01-31&customerId={customer.Id}";
        var first = await admin.GetFromJsonAsync<JsonElement>(path);
        // Stránkování je dočasně vypnuté.
        var second = await admin.GetFromJsonAsync<JsonElement>($"{path}&page=2");
        var empty = await admin.GetFromJsonAsync<JsonElement>($"{path}&page=3");
        Assert.Equal(105, first.GetProperty("count").GetInt32());
        Assert.Equal(26.25m, first.GetProperty("totalHours").GetDecimal());
        var firstSummary = Assert.Single(first.GetProperty("customerSummaries").EnumerateArray());
        Assert.Equal(105, firstSummary.GetProperty("count").GetInt32());
        Assert.Equal(26.25m, firstSummary.GetProperty("totalHours").GetDecimal());
        Assert.Equal(26.25m, second.GetProperty("totalHours").GetDecimal());
        Assert.Equal(105, first.GetProperty("items").GetArrayLength());
        Assert.Equal(105, second.GetProperty("items").GetArrayLength());
        Assert.Equal(105, empty.GetProperty("items").GetArrayLength());
        var ids = first.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(105, ids.Distinct().Count());
        var oldEntry = first.GetProperty("items")[0];
        Assert.True(oldEntry.GetProperty("startTime").ValueKind == JsonValueKind.Null);
        Assert.True(oldEntry.GetProperty("calculatedHours").ValueKind == JsonValueKind.Null);
        Assert.Equal(0m, oldEntry.GetProperty("extraHours").GetDecimal());
        var version = oldEntry.GetProperty("version").GetGuid();
        using var worker = factory.CreateClient();
        var workerCsrf = await worker.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var workerLogin = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        workerLogin.Headers.Add("X-CSRF-TOKEN", workerCsrf.GetProperty("token").GetString());
        workerLogin.Content = JsonContent.Create(new { username = owner.Username, password = ApiFactory.Password });
        (await worker.SendAsync(workerLogin)).EnsureSuccessStatusCode();
        using var correction = new HttpRequestMessage(HttpMethod.Put,
            $"/api/entries/{oldEntry.GetProperty("id").GetGuid()}/hours");
        var correctionToken = await worker.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        correction.Headers.Add("X-CSRF-TOKEN", correctionToken.GetProperty("token").GetString());
        correction.Content = JsonContent.Create(new { hours = 0.5m, version });
        (await worker.SendAsync(correction)).EnsureSuccessStatusCode();
        var correctedPage = await admin.GetFromJsonAsync<JsonElement>(path);
        var correctedEntry = correctedPage.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == oldEntry.GetProperty("id").GetGuid());
        Assert.Equal(0.5m, correctedEntry.GetProperty("hours").GetDecimal());
        Assert.Equal(JsonValueKind.Null, correctedEntry.GetProperty("startTime").ValueKind);
        Assert.Equal(JsonValueKind.Null, correctedEntry.GetProperty("calculatedHours").ValueKind);
        Assert.Equal(0m, correctedEntry.GetProperty("extraHours").GetDecimal());
    }
}

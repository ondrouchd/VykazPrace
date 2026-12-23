using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using VykazPrace.Api;

namespace VykazPrace.Tests;

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class EntryOrderingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task EntryDateDirection_SortsAllEntriesAndKeepsMorningFirst()
    {
        using var admin = factory.CreateClient();
        await ApiTests.Login(admin, "admin");
        var workerId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            db.Users.Add(new AppUser
            {
                Id = workerId, Username = $"sort-{workerId}", DisplayName = "Sorting worker",
                PasswordHash = "not-used", Role = "Worker"
            });
            db.Customers.Add(new Customer { Id = customerId, Name = "Sorting customer", Alias = "SORT" });
            db.Entries.AddRange(Enumerable.Range(0, 101).Reverse().Select(index => new WorkEntry
            {
                Id = Guid.NewGuid(), UserId = workerId, CustomerId = customerId,
                Date = new DateOnly(2024, 1, 1), Description = $"Entry {index}", Hours = 1,
                StartTime = index == 100 ? null : new TimeOnly(8, 0).AddMinutes(index),
                EndTime = index == 100 ? null : new TimeOnly(9, 0).AddMinutes(index)
            }));
            db.Entries.Add(new WorkEntry
            {
                Id = Guid.NewGuid(), UserId = workerId, CustomerId = customerId,
                Date = new DateOnly(2024, 1, 2), Description = "Newer day", Hours = 1
            });
            await db.SaveChangesAsync();
        }
        var period = $"/api/entries/?from=2024-01-01&to=2024-01-02&userId={workerId}";
        var ascending = await admin.GetFromJsonAsync<JsonElement>($"{period}&dateDirection=asc");
        var firstItems = ascending.GetProperty("items").Deserialize<EntryView[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(102, firstItems.Length);
        Assert.Equal(Enumerable.Range(0, 100).Select(index => $"Entry {index}"), firstItems.Take(100).Select(entry => entry.Description));
        Assert.Equal(new[] { "Entry 100", "Newer day" }, firstItems.Skip(100).Select(entry => entry.Description));
        foreach (var direction in new[] { "", "&dateDirection=desc" })
        {
            var descending = await admin.GetFromJsonAsync<JsonElement>($"{period}{direction}");
            var descriptions = descending.GetProperty("items").EnumerateArray()
                .Select(entry => entry.GetProperty("description").GetString()).ToArray();
            Assert.Equal("Newer day", descriptions[0]);
            Assert.Equal("Entry 0", descriptions[1]);
            Assert.Equal("Entry 100", descriptions[^1]);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{period}&dateDirection=invalid")).StatusCode);
    }
}

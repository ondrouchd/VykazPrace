using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using VykazPrace.Api;
using static VykazPrace.Tests.ApiTests;

namespace VykazPrace.Tests;

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class NonBillableApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task NonBillableEntriesAppearInOverviewWithoutContributingHoursOrReports()
    {
        using var admin = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Login(admin, "admin");
        var customerResponse = await Send(admin, HttpMethod.Post, "/api/admin/customers",
            new { name = "Estimacni projekt", alias = "EST" });
        Assert.Equal(HttpStatusCode.Created, customerResponse.StatusCode);
        var customer = (await customerResponse.Content.ReadFromJsonAsync<Customer>())!;
        var userResponse = await Send(admin, HttpMethod.Post, "/api/admin/users",
            new { username = "estimate-worker", displayName = "Estimate Worker", password = ApiFactory.Password });
        Assert.Equal(HttpStatusCode.Created, userResponse.StatusCode);
        var worker = (await userResponse.Content.ReadFromJsonAsync<UserView>())!;
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put,
            $"/api/admin/workers/{worker.Id}/customers", new { customerIds = new[] { customer.Id } })).StatusCode);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Login(client, worker.Username);
        var input = new EntryInput(new DateOnly(2024, 2, 20), customer.Id, "HiddenEstimate", 1m,
            StartTime: new TimeOnly(8, 0), EndTime: new TimeOnly(9, 0), IsNonBillable: true);
        Assert.Equal(HttpStatusCode.Created, (await Send(client, HttpMethod.Post, "/api/entries/", input)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(client, HttpMethod.Post, "/api/entries/",
            input with { Description = "VisibleWork", IsNonBillable = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(client, HttpMethod.Post, "/api/entries/",
            input with { Date = new DateOnly(2024, 2, 21), Description = "OnlyEstimate" })).StatusCode);

        var overview = await client.GetFromJsonAsync<JsonElement>("/api/entries/?from=2024-02-01&to=2024-02-29");
        Assert.Equal(1, overview.GetProperty("count").GetInt32());
        Assert.Equal("VisibleWork", overview.GetProperty("items")[0].GetProperty("description").GetString());
        var detailed = await client.GetFromJsonAsync<JsonElement>(
            "/api/entries/?from=2024-02-01&to=2024-02-29&includeNonBillable=true");
        Assert.Equal(3, detailed.GetProperty("count").GetInt32());
        Assert.Equal(1m, detailed.GetProperty("totalHours").GetDecimal());
        Assert.Equal(2, detailed.GetProperty("items").EnumerateArray()
            .Count(item => item.GetProperty("isNonBillable").GetBoolean()));
        var customerSummary = Assert.Single(detailed.GetProperty("customerSummaries").EnumerateArray());
        Assert.Equal(3, customerSummary.GetProperty("count").GetInt32());
        Assert.Equal(1m, customerSummary.GetProperty("totalHours").GetDecimal());
        var days = detailed.GetProperty("dailyWorkSummaries").EnumerateArray().ToArray();
        Assert.Equal(2, days.Length);
        Assert.Equal(1m, days[0].GetProperty("hours").GetDecimal());
        Assert.Equal(0m, days[1].GetProperty("hours").GetDecimal());
        var pending = (await client.GetFromJsonAsync<EntryView[]>("/api/entries/non-billable"))!;
        Assert.Equal(2, pending.Length);
        var estimate = Assert.Single(pending, item => item.Description == "HiddenEstimate");
        Assert.True(estimate.IsNonBillable);
        Assert.Equal("HiddenEstimate", estimate.Description);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/entries/non-billable")).StatusCode);

        foreach (var route in new[] { "monthly?year=2024&month=2", "tasks?from=2024-02-01&to=2024-02-29" })
        {
            var split = route.Split('?');
            foreach (var format in new[] { "pdf", "rtf" })
            {
                var response = await client.GetAsync($"/api/reports/{split[0]}.{format}?{split[1]}");
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var bytes = await response.Content.ReadAsByteArrayAsync();
                string text;
                if (format == "pdf")
                {
                    using var document = PdfDocument.Open(bytes);
                    text = string.Join("\n", document.GetPages().Select(page => ContentOrderTextExtractor.GetText(page)));
                }
                else text = RtfText(bytes);
                Assert.Contains("VisibleWork", text);
                Assert.DoesNotContain("HiddenEstimate", text);
                Assert.DoesNotContain("OnlyEstimate", text);
            }
        }

        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, HttpMethod.Put, $"/api/entries/{estimate.Id}",
            input with { Version = estimate.Version, IsNonBillable = null })).StatusCode);
        estimate = Assert.Single((await client.GetFromJsonAsync<EntryView[]>("/api/entries/non-billable"))!,
            item => item.Description == "HiddenEstimate");
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, HttpMethod.Put, $"/api/entries/{estimate.Id}",
            input with { Version = estimate.Version, IsNonBillable = false })).StatusCode);
        Assert.Equal("OnlyEstimate",
            Assert.Single((await client.GetFromJsonAsync<EntryView[]>("/api/entries/non-billable"))!).Description);
        overview = await client.GetFromJsonAsync<JsonElement>("/api/entries/?from=2024-02-01&to=2024-02-29");
        Assert.Equal(2, overview.GetProperty("count").GetInt32());
    }
}

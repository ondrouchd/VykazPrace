using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using VykazPrace.Api;

namespace VykazPrace.Tests;

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class OrderWorkflowTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private HttpClient Client() => factory.CreateClient();

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method,
        string path, object? body = null)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    private static string RtfText(byte[] bytes)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(1252);
        var rtf = encoding.GetString(bytes);
        rtf = Regex.Replace(rtf, @"\\u(-?\d+)\??", match =>
            ((char)short.Parse(match.Groups[1].Value)).ToString());
        return Regex.Replace(rtf, @"\\'([0-9a-fA-F]{2})", match =>
            encoding.GetString([Convert.ToByte(match.Groups[1].Value, 16)]));
    }

    [Fact]
    public async Task ApprovedOrdersProduceDailyAndTaskReportsWithoutChangingMonthlyReport()
    {
        using var admin = Client();
        await ApiTests.Login(admin, "admin");
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var customerResult = await Send(admin, HttpMethod.Post, "/api/admin/customers",
            new { name = "Objednávkový zákazník", alias = $"O{suffix}" });
        Assert.Equal(HttpStatusCode.Created, customerResult.StatusCode);
        var customer = (await customerResult.Content.ReadFromJsonAsync<Customer>())!;
        var workerResult = await Send(admin, HttpMethod.Post, "/api/admin/users",
            new
            {
                username = $"orderworker{suffix}", displayName = "Objednávkový pracovník",
                password = ApiFactory.Password
            });
        Assert.Equal(HttpStatusCode.Created, workerResult.StatusCode);
        var worker = (await workerResult.Content.ReadFromJsonAsync<UserView>())!;
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put,
            $"/api/admin/workers/{worker.Id}/customers", new { customerIds = new[] { customer.Id } })).StatusCode);

        var orderInput = new WorkOrderInput(customer.Id, "OBJ-2026-001",
            "Doplnění úkolového reportu", 42_000m);
        var draftResult = await Send(admin, HttpMethod.Post, "/api/admin/orders", orderInput);
        Assert.Equal(HttpStatusCode.Created, draftResult.StatusCode);
        var draft = (await draftResult.Content.ReadFromJsonAsync<WorkOrderView>())!;

        using var workerClient = Client();
        await ApiTests.Login(workerClient, worker.Username);
        Assert.Empty((await workerClient.GetFromJsonAsync<WorkOrderView[]>("/api/orders"))!);
        var entry = new EntryInput(new DateOnly(2024, 12, 2), customer.Id,
            "Analýza datového modelu", 3.25m, StartTime: new TimeOnly(8, 0), EndTime: new TimeOnly(11, 15));
        var noOrder = entry with { Date = new DateOnly(2024, 11, 2), Description = "Práce bez objednávky" };
        Assert.Equal(HttpStatusCode.Created,
            (await Send(workerClient, HttpMethod.Post, "/api/entries/", noOrder)).StatusCode);
        var noOrderEntries = await workerClient.GetFromJsonAsync<JsonElement>(
            "/api/entries/?from=2024-11-01&to=2024-11-30");
        var savedEntry = Assert.Single(noOrderEntries.GetProperty("items").EnumerateArray());
        Assert.Equal("Práce bez objednávky", savedEntry.GetProperty("description").GetString());
        Assert.Equal(JsonValueKind.Null, savedEntry.GetProperty("workOrderId").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(workerClient, HttpMethod.Post, "/api/entries/",
            noOrder with { WorkOrderId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(workerClient, HttpMethod.Post, "/api/entries/",
            entry with { WorkOrderId = draft.Id })).StatusCode);

        var approvedResult = await Send(admin, HttpMethod.Put, $"/api/admin/orders/{draft.Id}",
            orderInput with { Approved = true, Version = draft.Version });
        Assert.Equal(HttpStatusCode.OK, approvedResult.StatusCode);
        var approved = (await approvedResult.Content.ReadFromJsonAsync<WorkOrderView>())!;
        Assert.Contains((await workerClient.GetFromJsonAsync<WorkOrderView[]>("/api/orders"))!,
            order => order.Id == approved.Id);
        Assert.Equal(HttpStatusCode.Created, (await Send(workerClient, HttpMethod.Post, "/api/entries/",
            entry with { WorkOrderId = approved.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(workerClient, HttpMethod.Post, "/api/entries/",
            entry with
            {
                StartTime = new TimeOnly(13, 0), EndTime = new TimeOnly(13, 45),
                WorkOrderId = approved.Id
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(workerClient, HttpMethod.Post, "/api/entries/",
            entry with
            {
                Date = new DateOnly(2024, 12, 3), Description = "Implementace a testy",
                StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(10, 15),
                WorkOrderId = approved.Id
            })).StatusCode);
        var pdfResponse = await workerClient.GetAsync(
            "/api/reports/tasks.pdf?from=2024-12-01&to=2024-12-17");
        Assert.Equal(HttpStatusCode.OK, pdfResponse.StatusCode);
        using (var pdf = PdfDocument.Open(await pdfResponse.Content.ReadAsByteArrayAsync()))
        {
            var text = string.Join("\n", pdf.GetPages()
                .Select(page => ContentOrderTextExtractor.GetText(page)));
            Assert.Contains("Rozpis podle dnů", text);
            Assert.Contains("Rozpis podle úkolů", text);
            Assert.Contains("OBJ-2026-001", text);
            Assert.Contains("Doplnění úkolového reportu", text);
            Assert.Contains("42 000,00 Kč", text);
            Assert.Contains("Celkem podle dnů: 5,25 h", text);
            Assert.Contains("Celkem podle úkolů: 5,25 h", text);
            Assert.DoesNotContain("Od–Do", text);
            Assert.DoesNotContain("08:00–11:15", text);
            Assert.Equal(2, Regex.Matches(text, Regex.Escape("Analýza datového modelu")).Count);
        }
        var rtfResponse = await workerClient.GetAsync(
            "/api/reports/tasks.rtf?from=2024-12-01&to=2024-12-17");
        Assert.Equal(HttpStatusCode.OK, rtfResponse.StatusCode);
        var rtfText = RtfText(await rtfResponse.Content.ReadAsByteArrayAsync());
        Assert.Contains("Celkem podle úkolů: 5,25 h", rtfText);
        Assert.DoesNotContain("Od–Do", rtfText);
        Assert.DoesNotContain("08:00–11:15", rtfText);
        var projectTask = await workerClient.GetAsync(
            $"/api/reports/tasks.pdf?from=2024-12-01&to=2024-12-17&customerId={customer.Id}");
        Assert.Equal(HttpStatusCode.OK, projectTask.StatusCode);
        Assert.Contains($"-{customer.Alias}.pdf",
            projectTask.Content.Headers.ContentDisposition?.FileNameStar ??
            projectTask.Content.Headers.ContentDisposition?.FileName);
        using (var projectPdf = PdfDocument.Open(await projectTask.Content.ReadAsByteArrayAsync()))
        {
            var text = string.Join("\n", projectPdf.GetPages()
                .Select(page => ContentOrderTextExtractor.GetText(page)));
            Assert.DoesNotContain(customer.Alias, text);
            Assert.DoesNotContain("historický záznam", text);
            Assert.Contains("OBJ-2026-001", text);
        }

        var originalPdf = await workerClient.GetAsync("/api/reports/monthly.pdf?year=2024&month=12");
        Assert.Equal(HttpStatusCode.OK, originalPdf.StatusCode);
        using var monthly = PdfDocument.Open(await originalPdf.Content.ReadAsByteArrayAsync());
        var monthlyText = string.Join("\n", monthly.GetPages()
            .Select(page => ContentOrderTextExtractor.GetText(page)));
        Assert.Contains("Analýza datového modelu", monthlyText);
        Assert.Contains("5,25", monthlyText);
        Assert.DoesNotContain("Rozpis podle úkolů", monthlyText);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await workerClient.GetAsync(
                "/api/reports/tasks.pdf?from=2024-12-18&to=2024-12-01")).StatusCode);
    }

    [Fact]
    public void TaskReport_AggregatesMatchingRowsAndDropsTimes()
    {
        var orderId = Guid.NewGuid();
        var rows = new[]
        {
            new TaskReportRow(new DateOnly(2026, 12, 1), new TimeOnly(8, 0), new TimeOnly(10, 0),
                "F", "OBJ-1", "Úkol", "Stejný popis", 2m, 10_000m, orderId),
            new TaskReportRow(new DateOnly(2026, 12, 1), new TimeOnly(13, 0), new TimeOnly(15, 0),
                "F", "OBJ-1", "Úkol", "Stejný popis", 2m, 10_000m, orderId),
            new TaskReportRow(new DateOnly(2026, 12, 1), new TimeOnly(15, 0), new TimeOnly(16, 0),
                "F", "OBJ-1", "Úkol", "Jiný popis", 1m, 10_000m, orderId)
        };

        var result = TaskReportPdf.AggregateRows(rows);

        Assert.Equal(2, result.Count);
        var combined = Assert.Single(result, row => row.Description == "Stejný popis");
        Assert.Equal(4m, combined.Hours);
        Assert.Null(combined.StartTime);
        Assert.Null(combined.EndTime);
    }

    [Fact]
    public void TaskReport_OmitsHistoricalLabelAndProjectAliasFromProjectExport()
    {
        var row = new TaskReportRow(new DateOnly(2026, 12, 1), new TimeOnly(8, 0), new TimeOnly(10, 0),
            "F", null, "Legacy task", "Legacy description", 2m, null, null);

        using var pdf = PdfDocument.Open(TaskReportPdf.Create(
            "Project", "Worker", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1), [row],
            projectOnly: true));
        var text = string.Join("\n", pdf.GetPages().Select(page => ContentOrderTextExtractor.GetText(page)));

        Assert.Contains("Legacy task", text);
        Assert.DoesNotContain("historický záznam", text);
        Assert.DoesNotContain("F ·", text);
        Assert.DoesNotContain("08:00–10:00", text);
    }
}

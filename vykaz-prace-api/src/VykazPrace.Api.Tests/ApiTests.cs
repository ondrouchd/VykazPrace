using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using VykazPrace.Api;

namespace VykazPrace.Tests;

public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    public const string Password = "Integration-test-password-2026!";
    public string BackupPath { get; } = Path.Combine(Path.GetTempPath(), "vykaz-tests-backups", Guid.NewGuid().ToString());

    public async Task InitializeAsync() => await postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Database"] = postgres.GetConnectionString(),
            ["Bootstrap:Username"] = "admin",
            ["Bootstrap:Password"] = Password,
            ["Company:Name"] = "Česká společnost",
            ["DataProtection:Path"] = Path.Combine(Path.GetTempPath(), "vykaz-tests", Guid.NewGuid().ToString()),
            ["DataRecovery:BackupPath"] = BackupPath
        }));
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await postgres.DisposeAsync();
        if (Directory.Exists(BackupPath)) Directory.Delete(BackupPath, true);
    }
}

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class ApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true
    });

    private static string NormalizePdfText(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static string RtfText(byte[] bytes)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(1252);
        var rtf = encoding.GetString(bytes);
        rtf = Regex.Replace(rtf, @"\\u(-?\d+)\??", match =>
            ((char)short.Parse(match.Groups[1].Value)).ToString());
        rtf = Regex.Replace(rtf, @"\\'([0-9a-fA-F]{2})", match =>
            encoding.GetString([Convert.ToByte(match.Groups[1].Value, 16)]));
        return rtf;
    }

    internal static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    internal static async Task Login(HttpClient client, string username, string password = ApiFactory.Password)
    {
        var response = await Send(client, HttpMethod.Post, "/api/auth/login", new { username, password });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task LocalHttp_AllowsLoginAndKeepsHttpsCookiesSecure()
    {
        await using var localFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Authentication:AllowLocalHttp"] = "true" }));
        });
        using var http = localFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        await Login(http, "admin");
        var entries = await http.GetFromJsonAsync<JsonElement>("/api/entries/");
        Assert.Equal(JsonValueKind.Array, entries.GetProperty("customerSummaries").ValueKind);

        using var https = localFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        var response = await https.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        Assert.Contains(response.Headers.GetValues("Set-Cookie"),
            cookie => cookie.Contains("vykaz-csrf=") && cookie.Contains("secure", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Production_DefaultCookiesRemainSecure()
    {
        await using var productionFactory = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var https = productionFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        var response = await https.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        Assert.Contains(response.Headers.GetValues("Set-Cookie"),
            cookie => cookie.Contains("__Host-vykaz-csrf=") && cookie.Contains("secure", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task EndToEnd_RolesHistoryValidationAndCzechPdf()
    {
        using var anonymous = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/entries/")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/auth/login",
            new { username = "admin", password = ApiFactory.Password })).StatusCode);

        using var admin = Client();
        await Login(admin, "admin");
        var superAdmin = await admin.GetFromJsonAsync<UserView>("/api/auth/me");
        Assert.Equal("SuperAdmin", superAdmin?.Role);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/controller/workers")).StatusCode);
        var customerResult = await Send(admin, HttpMethod.Post, "/api/admin/customers",
            new { name = "Vzorová společnost s.r.o.", officialName = "Vzorová společnost s.r.o.", alias = "G" });
        Assert.Equal(HttpStatusCode.Created, customerResult.StatusCode);
        var customer = await customerResult.Content.ReadFromJsonAsync<Customer>();
        Assert.NotNull(customer);
        Assert.Equal("Vzorová společnost s.r.o.", customer.OfficialName);
        var officialName = "Vzorová společnost – akciová společnost";
        var customerUpdate = await Send(admin, HttpMethod.Put, $"/api/admin/customers/{customer.Id}",
            new { name = customer.Name, officialName, alias = customer.Alias, active = true });
        Assert.Equal(HttpStatusCode.OK, customerUpdate.StatusCode);
        customer = await customerUpdate.Content.ReadFromJsonAsync<Customer>();
        Assert.NotNull(customer);
        Assert.Equal(officialName, customer.OfficialName);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Put,
            $"/api/admin/customers/{customer.Id}",
            new { name = customer.Name, officialName = new string('A', 201), alias = customer.Alias, active = true })).StatusCode);
        var secondCustomerResult = await Send(admin, HttpMethod.Post, "/api/admin/customers",
            new { name = "Vzorová firma", alias = "F" });
        Assert.Equal(HttpStatusCode.Created, secondCustomerResult.StatusCode);
        var secondCustomer = await secondCustomerResult.Content.ReadFromJsonAsync<Customer>();
        Assert.NotNull(secondCustomer);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(admin, HttpMethod.Post, "/api/admin/customers",
            new { name = "Duplicitní", alias = "g" })).StatusCode);
        var orderResult = await Send(admin, HttpMethod.Post, "/api/admin/orders",
            new WorkOrderInput(customer.Id, "BASE-G-001", "Hlavní úkol", 42_000m, Approved: true));
        Assert.Equal(HttpStatusCode.Created, orderResult.StatusCode);
        var workOrder = (await orderResult.Content.ReadFromJsonAsync<WorkOrderView>())!;
        var secondOrderResult = await Send(admin, HttpMethod.Post, "/api/admin/orders",
            new WorkOrderInput(secondCustomer.Id, "BASE-F-001", "Druhý úkol", 8_000m, Approved: true));
        Assert.Equal(HttpStatusCode.Created, secondOrderResult.StatusCode);
        var secondWorkOrder = (await secondOrderResult.Content.ReadFromJsonAsync<WorkOrderView>())!;
        var userResult = await Send(admin, HttpMethod.Post, "/api/admin/users",
            new { username = "worker", displayName = "Jiří Šťastný", password = ApiFactory.Password });
        Assert.Equal(HttpStatusCode.Created, userResult.StatusCode);
        var worker = await userResult.Content.ReadFromJsonAsync<UserView>();
        Assert.NotNull(worker);
        var secondUserResult = await Send(admin, HttpMethod.Post, "/api/admin/users",
            new { username = "worker2", displayName = "Druhý pracovník", password = ApiFactory.Password });
        Assert.Equal(HttpStatusCode.Created, secondUserResult.StatusCode);
        var secondWorker = await secondUserResult.Content.ReadFromJsonAsync<UserView>();
        Assert.NotNull(secondWorker);
        var controllerResult = await Send(admin, HttpMethod.Post, "/api/admin/users",
            new { username = "controller", displayName = "Kontrolor", password = ApiFactory.Password, role = "Controller" });
        Assert.Equal(HttpStatusCode.Created, controllerResult.StatusCode);
        var controllerUser = await controllerResult.Content.ReadFromJsonAsync<UserView>();
        Assert.NotNull(controllerUser);
        Assert.Equal("Controller", controllerUser?.Role);
        var controllerId = controllerUser!.Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Put,
            $"/api/admin/workers/{worker.Id}/customers", new { customerIds = new[] { Guid.NewGuid() } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put,
            $"/api/admin/workers/{worker.Id}/customers", new { customerIds = new[] { customer.Id, secondCustomer.Id } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put,
            $"/api/admin/controllers/{controllerId}/workers", new { workerIds = new[] { worker.Id } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Put,
            $"/api/admin/controllers/{controllerId}/workers", new { workerIds = new[] { controllerId } })).StatusCode);

        using var first = Client();
        using var second = Client();
        using var controller = Client();
        await Login(first, "worker");
        await Login(second, "worker2");
        await Login(controller, "controller");
        Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync("/api/controller/workers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await controller.GetAsync("/api/admin/users")).StatusCode);
        var assignedWorkers = await controller.GetFromJsonAsync<UserView[]>("/api/controller/workers");
        Assert.Equal(worker.Id, Assert.Single(assignedWorkers!).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(first, HttpMethod.Put,
            $"/api/admin/users/{worker.Id}/active", new { active = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(first, HttpMethod.Post, "/api/admin/customers",
            new { name = "Neoprávněný", alias = "X" })).StatusCode);

        var date = new DateOnly(2024, 2, 20);
        var payload = new EntryInput(date, customer.Id, "Příliš žluťoučký kůň úpěl ďábelské ódy.", 7.25m,
            StartTime: new TimeOnly(8, 15), EndTime: new TimeOnly(15, 30), WorkOrderId: workOrder.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Post, "/api/entries/",
            payload with { EndTime = new TimeOnly(7, 0) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Post, "/api/entries/",
            payload with { StartTime = null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Post, "/api/entries/",
            payload with { CustomerId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Post, "/api/entries/",
            payload with { Date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Post, "/api/entries/",
            payload with { ExtraHours = 0.001m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Post, "/api/entries/",
            payload with { ExtraHours = 17m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(second, HttpMethod.Post, "/api/entries/",
            payload with { CustomerId = customer.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(first, HttpMethod.Post, "/api/entries/",
            payload with { ExtraHours = 0.75m })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(first, HttpMethod.Post, "/api/entries/",
            payload with { CustomerId = secondCustomer.Id, Date = date.AddDays(-1), Hours = 1.5m, Description = "Dřívější práce",
                StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(10, 30),
                WorkOrderId = secondWorkOrder.Id })).StatusCode);

        const string period = "/api/entries/?from=2024-02-01&to=2024-02-29";
        var ownPage = await first.GetFromJsonAsync<JsonElement>(period);
        Assert.Equal(2, ownPage.GetProperty("count").GetInt32());
        Assert.Equal(9.5m, ownPage.GetProperty("totalHours").GetDecimal());
        var dailyWorkSummaries = ownPage.GetProperty("dailyWorkSummaries").EnumerateArray().ToList();
        Assert.Equal(2, dailyWorkSummaries.Count);
        Assert.Equal(8m, dailyWorkSummaries.Single(summary =>
            summary.GetProperty("date").GetDateTime().Date == date.ToDateTime(TimeOnly.MinValue).Date)
            .GetProperty("hours").GetDecimal());
        Assert.Equal("Jiří Šťastný", dailyWorkSummaries.Single(summary =>
            summary.GetProperty("date").GetDateTime().Date == date.ToDateTime(TimeOnly.MinValue).Date)
            .GetProperty("userName").GetString());
        Assert.Equal(worker.Id, dailyWorkSummaries.Single(summary =>
            summary.GetProperty("date").GetDateTime().Date == date.ToDateTime(TimeOnly.MinValue).Date)
            .GetProperty("userId").GetGuid());
        var customerSummaries = ownPage.GetProperty("customerSummaries").EnumerateArray().ToList();
        Assert.Equal(2, customerSummaries.Count);
        Assert.Equal(2, customerSummaries.Sum(summary => summary.GetProperty("count").GetInt32()));
        Assert.Equal(9.5m, customerSummaries.Sum(summary => summary.GetProperty("totalHours").GetDecimal()));
        Assert.Equal(8m, customerSummaries.Single(summary => summary.GetProperty("alias").GetString() == "G")
            .GetProperty("totalHours").GetDecimal());
        var emptyMonth = await first.GetFromJsonAsync<JsonElement>("/api/entries/?from=2024-01-01&to=2024-01-31");
        Assert.Equal(0, emptyMonth.GetProperty("count").GetInt32());
        Assert.Equal(0m, emptyMonth.GetProperty("totalHours").GetDecimal());
        Assert.Empty(emptyMonth.GetProperty("dailyWorkSummaries").EnumerateArray());
        Assert.Empty(emptyMonth.GetProperty("customerSummaries").EnumerateArray());
        var entry = ownPage.GetProperty("items")[0].Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(8m, entry.Hours);
        Assert.Equal(7.25m, entry.CalculatedHours);
        Assert.Equal(0.75m, entry.ExtraHours);
        Assert.Equal(new TimeOnly(8, 15), entry.StartTime);
        Assert.Equal(new TimeOnly(15, 30), entry.EndTime);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put,
            $"/api/admin/workers/{worker.Id}/customers", new { customerIds = new[] { customer.Id } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Put, $"/api/entries/{entry.Id}",
            payload with { CustomerId = secondCustomer.Id, Version = entry.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put,
            $"/api/admin/workers/{worker.Id}/customers", new { customerIds = new[] { customer.Id, secondCustomer.Id } })).StatusCode);
        var controllerPage = await controller.GetFromJsonAsync<JsonElement>(period);
        Assert.Equal(2, controllerPage.GetProperty("count").GetInt32());
        Assert.Equal(9.5m, controllerPage.GetProperty("totalHours").GetDecimal());
        Assert.Equal(8m, controllerPage.GetProperty("dailyWorkSummaries").EnumerateArray().Single(summary =>
            summary.GetProperty("date").GetDateTime().Date == date.ToDateTime(TimeOnly.MinValue).Date)
            .GetProperty("hours").GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, (await controller.GetAsync($"{period}&userId={secondWorker.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await controller.GetAsync("/api/reports/monthly.pdf?year=2024&month=2")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await controller.GetAsync(
            $"/api/reports/monthly.pdf?year=2024&month=2&userId={secondWorker.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await controller.GetAsync("/api/reports/monthly.rtf?year=2024&month=2")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await controller.GetAsync(
            $"/api/reports/monthly.rtf?year=2024&month=2&userId={secondWorker.Id}")).StatusCode);
        var controllerPdf = await controller.GetAsync(
            $"/api/reports/monthly.pdf?year=2024&month=2&userId={worker.Id}");
        Assert.Equal(HttpStatusCode.OK, controllerPdf.StatusCode);
        using (var document = PdfDocument.Open(await controllerPdf.Content.ReadAsByteArrayAsync()))
        {
            var text = NormalizePdfText(string.Join("\n",
                document.GetPages().Select(page => ContentOrderTextExtractor.GetText(page))));
            Assert.Contains("Více zákazníků", text);
            Assert.Contains(officialName, text);
            Assert.Contains("Vzorová firma (F)", text);
            Assert.Contains("Dodavatel: Jiří Šťastný", text);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(controller, HttpMethod.Delete,
            $"/api/entries/{entry.Id}?version={entry.Version}")).StatusCode);
        var controllerEdit = new EntryInput(entry.Date, entry.CustomerId, "Kontrolní úprava", entry.Hours,
            entry.Version, entry.StartTime, entry.EndTime, entry.ExtraHours);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}", controllerEdit)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/hours", new HoursCorrectionInput(7m, entry.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(first, HttpMethod.Put,
            $"/api/entries/{entry.Id}/controller-time",
            new ControllerTimeUpdateInput(new TimeOnly(8, 15), new TimeOnly(16, 15), entry.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/controller-time",
            new ControllerTimeUpdateInput(new TimeOnly(16, 15), new TimeOnly(8, 15), entry.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/controller-time",
            new ControllerTimeUpdateInput(new TimeOnly(0, 0), new TimeOnly(23, 30), entry.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/extra",
            new ControllerExtraUpdateInput(1.25m, entry.Version))).StatusCode);
        var editedByController = await controller.GetFromJsonAsync<JsonElement>(period);
        var changedEntry = editedByController.GetProperty("items").EnumerateArray()
            .Select(item => item.Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            .Single(item => item.Id == entry.Id);
        Assert.Equal(entry.Description, changedEntry.Description);
        Assert.Equal(entry.Date, changedEntry.Date);
        Assert.Equal(entry.CustomerId, changedEntry.CustomerId);
        Assert.Equal(entry.StartTime, changedEntry.StartTime);
        Assert.Equal(entry.EndTime, changedEntry.EndTime);
        Assert.Equal(entry.CalculatedHours, changedEntry.CalculatedHours);
        Assert.Equal(1.25m, changedEntry.ExtraHours);
        Assert.Equal(8.5m, changedEntry.Hours);
        Assert.Equal(10m, editedByController.GetProperty("totalHours").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/extra",
            new ControllerExtraUpdateInput(1.5m, entry.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/extra",
            new ControllerExtraUpdateInput(entry.ExtraHours, changedEntry.Version))).StatusCode);
        var afterExtraRestore = await controller.GetFromJsonAsync<JsonElement>(period);
        var extraRestoredEntry = afterExtraRestore.GetProperty("items").EnumerateArray()
            .Select(item => item.Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            .Single(item => item.Id == entry.Id);
        Assert.Equal(entry.Hours, extraRestoredEntry.Hours);
        Assert.Equal(entry.StartTime, extraRestoredEntry.StartTime);
        Assert.Equal(entry.EndTime, extraRestoredEntry.EndTime);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/controller-time",
            new ControllerTimeUpdateInput(new TimeOnly(8, 15), new TimeOnly(16, 15), extraRestoredEntry.Version))).StatusCode);
        var changedByTime = await controller.GetFromJsonAsync<JsonElement>(period);
        var timeUpdatedEntry = changedByTime.GetProperty("items").EnumerateArray()
            .Select(item => item.Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            .Single(item => item.Id == entry.Id);
        Assert.Equal(8m, timeUpdatedEntry.CalculatedHours);
        Assert.Equal(entry.ExtraHours, timeUpdatedEntry.ExtraHours);
        Assert.Equal(8.75m, timeUpdatedEntry.Hours);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/controller-time",
            new ControllerTimeUpdateInput(entry.StartTime, entry.EndTime, timeUpdatedEntry.Version))).StatusCode);
        var restoredByController = await first.GetFromJsonAsync<JsonElement>(period);
        entry = restoredByController.GetProperty("items").EnumerateArray()
            .Select(item => item.Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            .Single(item => item.Id == entry.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/extra", new ControllerExtraUpdateInput(-0.01m, entry.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{entry.Id}/extra", new ControllerExtraUpdateInput(17m, entry.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(first, HttpMethod.Put,
            $"/api/entries/{entry.Id}/extra", new ControllerExtraUpdateInput(1.25m, entry.Version))).StatusCode);
        var workerExtraUpdate = await first.GetFromJsonAsync<JsonElement>(period);
        var workerExtraEntry = workerExtraUpdate.GetProperty("items").EnumerateArray()
            .Select(item => item.Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            .Single(item => item.Id == entry.Id);
        Assert.Equal(entry.StartTime, workerExtraEntry.StartTime);
        Assert.Equal(entry.EndTime, workerExtraEntry.EndTime);
        Assert.Equal(entry.CalculatedHours, workerExtraEntry.CalculatedHours);
        Assert.Equal(8.5m, workerExtraEntry.Hours);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(first, HttpMethod.Put,
            $"/api/entries/{entry.Id}/extra", new ControllerExtraUpdateInput(entry.ExtraHours, workerExtraEntry.Version))).StatusCode);
        var workerExtraRestored = await first.GetFromJsonAsync<JsonElement>(period);
        entry = workerExtraRestored.GetProperty("items").EnumerateArray()
            .Select(item => item.Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            .Single(item => item.Id == entry.Id);
        var otherPage = await second.GetFromJsonAsync<JsonElement>(period);
        Assert.Equal(0, otherPage.GetProperty("count").GetInt32());
        var unassignedEntry = new WorkEntry
        {
            Id = Guid.NewGuid(), UserId = secondWorker.Id, CustomerId = customer.Id,
            Date = date, Description = "Nepřiřazený výkaz", Hours = 1m
        };
        using (var assignmentScope = factory.Services.CreateScope())
        {
            var assignmentDb = assignmentScope.ServiceProvider.GetRequiredService<AppDb>();
            assignmentDb.Entries.Add(unassignedEntry);
            await assignmentDb.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{unassignedEntry.Id}",
            payload with { Version = unassignedEntry.Version, Description = "Nepřiřazený záznam" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{unassignedEntry.Id}/controller-time",
            new ControllerTimeUpdateInput(new TimeOnly(8, 0), new TimeOnly(9, 0), unassignedEntry.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(controller, HttpMethod.Put,
            $"/api/entries/{unassignedEntry.Id}/extra",
            new ControllerExtraUpdateInput(0.5m, unassignedEntry.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync($"{period}&userId={worker.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(second, HttpMethod.Put, $"/api/entries/{entry.Id}",
            payload with { Version = entry.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(second, HttpMethod.Delete,
            $"/api/entries/{entry.Id}?version={entry.Version}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(admin, HttpMethod.Put, $"/api/entries/{entry.Id}",
            payload with { Version = entry.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(second, HttpMethod.Put, $"/api/entries/{entry.Id}/hours",
            new { hours = 6.5m, version = entry.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Put, $"/api/entries/{entry.Id}/hours",
            new { hours = 25m, version = entry.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Put, $"/api/entries/{entry.Id}/hours",
            new { hours = 1.001m, version = entry.Version })).StatusCode);
        var adminPage = await admin.GetFromJsonAsync<JsonElement>($"{period}&userId={worker.Id}&customerId={customer.Id}");
        Assert.Equal(1, adminPage.GetProperty("count").GetInt32());
        Assert.Equal(8m, adminPage.GetProperty("totalHours").GetDecimal());
        var filteredSummary = Assert.Single(adminPage.GetProperty("customerSummaries").EnumerateArray());
        Assert.Equal("G", filteredSummary.GetProperty("alias").GetString());
        Assert.Equal(1, filteredSummary.GetProperty("count").GetInt32());
        Assert.Equal(8m, filteredSummary.GetProperty("totalHours").GetDecimal());
        var noMatch = await admin.GetFromJsonAsync<JsonElement>($"{period}&customerId={Guid.NewGuid()}");
        Assert.Equal(0, noMatch.GetProperty("count").GetInt32());
        Assert.Empty(noMatch.GetProperty("customerSummaries").EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, (await Send(admin, HttpMethod.Put, $"/api/admin/customers/{customer.Id}",
            new { name = customer.Name, officialName = customer.OfficialName, alias = customer.Alias, active = false })).StatusCode);
        var activeCustomers = await first.GetFromJsonAsync<Customer[]>("/api/customers");
        Assert.Equal("F", Assert.Single(activeCustomers!).Alias);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Post, "/api/entries/", payload)).StatusCode);
        var staleVersion = entry.Version;
        Assert.Equal(HttpStatusCode.NoContent, (await Send(first, HttpMethod.Put, $"/api/entries/{entry.Id}",
            payload with { Version = entry.Version, StartTime = entry.StartTime, EndTime = entry.EndTime, ExtraHours = 1.25m })).StatusCode);
        var editedPage = await first.GetFromJsonAsync<JsonElement>(period);
        entry = editedPage.GetProperty("items")[0].Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(8.5m, entry.Hours);
        Assert.Equal(7.25m, entry.CalculatedHours);
        Assert.Equal(1.25m, entry.ExtraHours);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(first, HttpMethod.Put, $"/api/entries/{entry.Id}",
            payload with { Version = staleVersion })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(first, HttpMethod.Delete,
            $"/api/entries/{entry.Id}?version={staleVersion}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(first, HttpMethod.Put, $"/api/entries/{entry.Id}/hours",
            new { hours = 6.5m, version = staleVersion })).StatusCode);
        var currentPage = await first.GetFromJsonAsync<JsonElement>(period);
        entry = currentPage.GetProperty("items")[0].Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(HttpStatusCode.NoContent, (await Send(first, HttpMethod.Put, $"/api/entries/{entry.Id}/hours",
            new { hours = 6.5m, version = entry.Version })).StatusCode);
        var adjustedPage = await first.GetFromJsonAsync<JsonElement>(period);
        entry = adjustedPage.GetProperty("items")[0].Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(6.5m, entry.Hours);
        Assert.Equal(7.25m, entry.CalculatedHours);
        Assert.Equal(1.25m, entry.ExtraHours);
        Assert.Equal(new TimeOnly(8, 15), entry.StartTime);
        Assert.Equal(new TimeOnly(15, 30), entry.EndTime);
        Assert.Equal(6.5m, adjustedPage.GetProperty("dailyWorkSummaries").EnumerateArray().Single(summary =>
            summary.GetProperty("date").GetDateTime().Date == date.ToDateTime(TimeOnly.MinValue).Date)
            .GetProperty("hours").GetDecimal());
        var recalculatedByTime = payload with
        {
            Version = entry.Version,
            EndTime = new TimeOnly(16, 30),
            ExtraHours = entry.ExtraHours
        };
        Assert.Equal(HttpStatusCode.NoContent, (await Send(first, HttpMethod.Put,
            $"/api/entries/{entry.Id}", recalculatedByTime)).StatusCode);
        var recalculatedPage = await first.GetFromJsonAsync<JsonElement>(period);
        var recalculatedEntry = recalculatedPage.GetProperty("items").EnumerateArray()
            .Select(item => item.Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            .Single(item => item.Id == entry.Id);
        Assert.Equal(8.25m, recalculatedEntry.CalculatedHours);
        Assert.Equal(1.25m, recalculatedEntry.ExtraHours);
        Assert.Equal(9.5m, recalculatedEntry.Hours);
        Assert.Equal(11m, recalculatedPage.GetProperty("totalHours").GetDecimal());
        Assert.Equal(9.5m, recalculatedPage.GetProperty("dailyWorkSummaries").EnumerateArray().Single(summary =>
            summary.GetProperty("date").GetDateTime().Date == date.ToDateTime(TimeOnly.MinValue).Date)
            .GetProperty("hours").GetDecimal());
        Assert.Equal(HttpStatusCode.NoContent, (await Send(first, HttpMethod.Put,
            $"/api/entries/{entry.Id}", recalculatedByTime with
            {
                Version = recalculatedEntry.Version,
                EndTime = entry.EndTime
            })).StatusCode);
        var restoredTimePage = await first.GetFromJsonAsync<JsonElement>(period);
        var restoredTimeEntry = restoredTimePage.GetProperty("items").EnumerateArray()
            .Select(item => item.Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            .Single(item => item.Id == entry.Id);
        Assert.Equal(8.5m, restoredTimeEntry.Hours);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(first, HttpMethod.Put,
            $"/api/entries/{entry.Id}/hours", new { hours = 6.5m, version = restoredTimeEntry.Version })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync($"/api/reports/monthly.pdf?year=2024&month=2&userId={worker.Id}")).StatusCode);
        var pdf = await first.GetAsync("/api/reports/monthly.pdf?year=2024&month=2");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
        using (var document = PdfDocument.Open(bytes))
        {
            var text = string.Join("\n", document.GetPages().Select(page => ContentOrderTextExtractor.GetText(page)));
            Assert.Contains("Jiří Šťastný", text);
            Assert.Contains("Výkaz práce", text);
            Assert.Contains("únor 2024", text);
            Assert.Contains("Více zákazníků", text);
            Assert.Contains("Příliš žluťoučký kůň úpěl ďábelské ódy.", text);
            Assert.Contains("Dřívější práce", text);
            Assert.Contains("Celkem za všechny zákazníky", text);
            Assert.Contains("8", text);
            Assert.Contains("Schválil:", text);
            Assert.Contains("Dne:", text);
            Assert.DoesNotContain("Klient", text);
            Assert.DoesNotContain("8:15", text);
            Assert.DoesNotContain("15:30", text);
            Assert.DoesNotContain("9:00", text);
            Assert.Contains("19. 2. 2024", text);
            Assert.Contains("20. 2. 2024", text);
            Assert.Contains(document.GetPages().SelectMany(page => page.Letters), letter => letter.FontName?.Contains("Noto Sans") == true);
        }
        var customerPdf = await first.GetAsync($"/api/reports/monthly.pdf?year=2024&month=2&customerId={customer.Id}");
        Assert.Equal(HttpStatusCode.OK, customerPdf.StatusCode);
        Assert.Contains($"-{customer.Alias}.pdf", customerPdf.Content.Headers.ContentDisposition?.FileNameStar
            ?? customerPdf.Content.Headers.ContentDisposition?.FileName);
        using (var document = PdfDocument.Open(await customerPdf.Content.ReadAsByteArrayAsync()))
        {
            var text = string.Join("\n", document.GetPages().Select(page => ContentOrderTextExtractor.GetText(page)));
            var normalizedText = NormalizePdfText(text);
            Assert.Contains(officialName, normalizedText);
            Assert.Contains("Dodavatel: Jiří Šťastný", normalizedText);
            Assert.Contains("Příliš žluťoučký kůň úpěl ďábelské ódy.", text);
            Assert.DoesNotContain("Dřívější práce", text);
            Assert.Contains("Celkem 6,5", normalizedText);
            Assert.Contains("Schválil:", text);
            Assert.Contains("Dne:", text);
            Assert.DoesNotContain("Klient", text);
            Assert.DoesNotContain("Vzorová společnost s.r.o.", normalizedText);
        }
        var customerRtf = await controller.GetAsync(
            $"/api/reports/monthly.rtf?year=2024&month=2&userId={worker.Id}&customerId={customer.Id}");
        Assert.Equal(HttpStatusCode.OK, customerRtf.StatusCode);
        Assert.Equal("application/rtf", customerRtf.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"-{customer.Alias}.rtf", customerRtf.Content.Headers.ContentDisposition?.FileNameStar
            ?? customerRtf.Content.Headers.ContentDisposition?.FileName);
        var rtfBytes = await customerRtf.Content.ReadAsByteArrayAsync();
        Assert.All(rtfBytes, value => Assert.InRange(value, (byte)0, (byte)0x7f));
        var rawRtf = Encoding.ASCII.GetString(rtfBytes);
        Assert.Contains(@"\ansicpg1252", rawRtf);
        Assert.Contains(@"\uc1", rawRtf);
        Assert.Contains(@"\u352?", rawRtf);
        Assert.Contains(@"\u269?", rawRtf);
        Assert.Contains(@"\u8211?", rawRtf);
        var rtf = RtfText(rtfBytes);
        Assert.StartsWith(@"{\rtf", rtf);
        Assert.Contains("Výkaz práce – únor 2024", rtf);
        Assert.Contains(officialName, rtf);
        // RTF contains separate odd/even page headers; neither is a per-entry label.
        Assert.Equal(2, rtf.Split(officialName, StringSplitOptions.None).Length - 1);
        Assert.Contains("Jiří Šťastný", rtf);
        Assert.Contains("Příliš žluťoučký kůň úpěl ďábelské ódy.", rtf);
        Assert.Contains("6,5", rtf);
        Assert.Contains("Celkem", rtf);
        Assert.Matches(@"Celkem\\cell.*?6,5\\cell", rtf);
        Assert.Contains("Schválil:", rtf);
        Assert.Contains("Dne:", rtf);
        Assert.DoesNotContain("Klient", rtf);
        Assert.DoesNotContain("Dřívější práce", rtf);
        Assert.DoesNotContain("8:15", rtf);
        Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync(
            $"/api/reports/monthly.rtf?year=2024&month=2&userId={worker.Id}")).StatusCode);
        var controllerCustomerPdf = await controller.GetAsync(
            $"/api/reports/monthly.pdf?year=2024&month=2&userId={worker.Id}&customerId={customer.Id}");
        Assert.Equal(HttpStatusCode.OK, controllerCustomerPdf.StatusCode);
        using (var document = PdfDocument.Open(await controllerCustomerPdf.Content.ReadAsByteArrayAsync()))
        {
            var text = NormalizePdfText(string.Join("\n",
                document.GetPages().Select(page => ContentOrderTextExtractor.GetText(page))));
            Assert.Contains(officialName, text);
            Assert.Contains("Dodavatel: Jiří Šťastný", text);
        }
        var adminPdf = await admin.GetAsync($"/api/reports/monthly.pdf?year=2024&month=2&userId={worker.Id}&customerId={customer.Id}");
        Assert.Equal(HttpStatusCode.OK, adminPdf.StatusCode);
        using (var document = PdfDocument.Open(await adminPdf.Content.ReadAsByteArrayAsync()))
        {
            var text = NormalizePdfText(string.Join("\n",
                document.GetPages().Select(page => ContentOrderTextExtractor.GetText(page))));
            Assert.Contains(officialName, text);
            Assert.Contains("Dodavatel: Jiří Šťastný", text);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await first.GetAsync(
            $"/api/reports/monthly.pdf?year=2024&month=2&customerId={Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await first.GetAsync("/api/reports/monthly.pdf?year=2024&month=13")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync("/api/reports/monthly.pdf?year=2024&month=3")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await first.GetAsync("/api/entries/?from=2024-03-01&to=2024-02-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await first.GetAsync("/api/entries/?from=2020-01-01&to=2024-02-01")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync("/api/entries/?from=9999-12-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await first.GetAsync($"{period}&page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Post, "/api/admin/users",
            new { username = "short", displayName = "Krátké heslo", password = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(admin, HttpMethod.Post, "/api/admin/users",
            new { username = "WORKER", displayName = "Duplicitní", password = ApiFactory.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(first, HttpMethod.Post, "/api/auth/password",
            new { currentPassword = "incorrect", newPassword = "Long-enough-password-123!" })).StatusCode);
        var beforeAccessChanges = await first.GetFromJsonAsync<JsonElement>(period);
        var entryToDelete = beforeAccessChanges.GetProperty("items")[0]
            .Deserialize<EntryView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(HttpStatusCode.NoContent, (await Send(first, HttpMethod.Delete,
            $"/api/entries/{entryToDelete.Id}?version={entryToDelete.Version}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put, $"/api/admin/users/{worker.Id}/active",
            new { active = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(first, HttpMethod.Post, "/api/auth/login",
            new { username = "worker", password = ApiFactory.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put, $"/api/admin/users/{worker.Id}/active",
            new { active = true })).StatusCode);
        await Login(first, "worker");
        using (var anonymousSuggestions = Client())
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await anonymousSuggestions.GetAsync("/api/entries/description-suggestions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/entries/description-suggestions")).StatusCode);
        var today = Validation.Today(TimeProvider.System);
        var suggestionEntries = new[]
        {
            new WorkEntry { Id = Guid.NewGuid(), UserId = worker.Id, CustomerId = customer.Id,
                Date = today.AddDays(-1), Description = "Kontrola čerpadla", Hours = 1m },
            new WorkEntry { Id = Guid.NewGuid(), UserId = worker.Id, CustomerId = customer.Id,
                Date = today.AddDays(-10), Description = "Kontrola čerpadla", Hours = 1m },
            new WorkEntry { Id = Guid.NewGuid(), UserId = worker.Id, CustomerId = customer.Id,
                Date = today.AddDays(-2), Description = "Kontrola ventilu", Hours = 1m },
            new WorkEntry { Id = Guid.NewGuid(), UserId = worker.Id, CustomerId = customer.Id,
                Date = today.AddDays(-31), Description = "Kontrola stará", Hours = 1m },
            new WorkEntry { Id = Guid.NewGuid(), UserId = worker.Id, CustomerId = customer.Id,
                Date = today.AddDays(-3), Description = "Ověření 100% zařízení", Hours = 1m },
            new WorkEntry { Id = Guid.NewGuid(), UserId = secondWorker.Id, CustomerId = customer.Id,
                Date = today.AddDays(-1), Description = "Kontrola cizí", Hours = 1m }
        };
        var suggestionEntryIds = suggestionEntries.Select(entry => entry.Id).ToArray();
        await using (var suggestionScope = factory.Services.CreateAsyncScope())
        {
            var suggestionDb = suggestionScope.ServiceProvider.GetRequiredService<AppDb>();
            suggestionDb.Entries.AddRange(suggestionEntries);
            await suggestionDb.SaveChangesAsync();
        }
        var suggestions = await first.GetFromJsonAsync<string[]>(
            "/api/entries/description-suggestions?query=Kontrola");
        Assert.NotNull(suggestions);
        Assert.Equal(["Kontrola čerpadla", "Kontrola ventilu"], suggestions);
        var recentSuggestions = await first.GetFromJsonAsync<string[]>("/api/entries/description-suggestions");
        Assert.NotNull(recentSuggestions);
        Assert.Contains("Kontrola čerpadla", recentSuggestions);
        Assert.DoesNotContain("Kontrola stará", recentSuggestions);
        Assert.DoesNotContain("Kontrola cizí", recentSuggestions);
        var literalPercent = await first.GetFromJsonAsync<string[]>(
            "/api/entries/description-suggestions?query=%25");
        Assert.NotNull(literalPercent);
        Assert.Equal(["Ověření 100% zařízení"], literalPercent);
        Assert.Equal(HttpStatusCode.BadRequest, (await first.GetAsync(
            $"/api/entries/description-suggestions?query={new string('x', 101)}")).StatusCode);
        await using (var cleanupScope = factory.Services.CreateAsyncScope())
        {
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<AppDb>();
            cleanupDb.Entries.RemoveRange(await cleanupDb.Entries
                .Where(entry => suggestionEntryIds.Contains(entry.Id)).ToListAsync());
            await cleanupDb.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Post, $"/api/admin/users/{worker.Id}/password",
            new { password = "Changed-password-123!" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/auth/me")).StatusCode);
        await Login(first, "worker", "Changed-password-123!");
        Assert.Equal(HttpStatusCode.NoContent, (await Send(first, HttpMethod.Post, "/api/auth/password",
            new { currentPassword = "Changed-password-123!", newPassword = "Another-password-123!" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(second, HttpMethod.Post, "/api/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync(period)).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        Assert.False(db.Database.HasPendingModelChanges());
        var stored = await db.Users.SingleAsync(user => user.Username == "worker");
        Assert.NotEqual(ApiFactory.Password, stored.PasswordHash);
        var storedSuperAdmin = await db.Users.SingleAsync(user => user.Username == "admin");
        Assert.Equal("SuperAdmin", storedSuperAdmin.Role);
        Assert.NotEqual(ApiFactory.Password, storedSuperAdmin.PasswordHash);
        Assert.Single(await db.Entries.Where(item => item.UserId == worker.Id).ToListAsync());
    }

    [Fact]
    public void Pdf_EmbedsCompleteFontsAndNormalizesTextForDisplay()
    {
        using var client = Client();
        const string text = "Příliš žluťoučký kůň úpěl ďábelské ódy. ČŘŠŽĚŮŤĎŇ";
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var date = new DateOnly(2024, 2, 1);
        var customer = "Žluťoučký zákazník".Normalize(NormalizationForm.FormD);
        var task = new TaskReportRow(date, null, null, "A", null, decomposed, decomposed, 1, null, null);
        var monthly = new ReportRow(date, Guid.NewGuid(), Guid.NewGuid(), "A", customer, decomposed, 1);
        var reports = new[]
        {
            MonthlyPdf.Create(customer, "Jiří", date, [monthly]),
            TaskReportPdf.Create(customer, "Jiří", date, date, [task], true)
        };
        foreach (var bytes in reports)
        {
            using var extracted = PdfDocument.Open(bytes);
            var pdfText = string.Join("\n", extracted.GetPages().Select(page => ContentOrderTextExtractor.GetText(page)));
            Assert.Contains(text, pdfText);
            Assert.Contains("Žluťoučký zákazník", pdfText);

            using var pdf = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(bytes),
                PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
            var streams = pdf.Internals.GetAllObjects().OfType<PdfSharp.Pdf.PdfDictionary>()
                .Where(dictionary => dictionary.Stream != null)
                .Select(dictionary => dictionary.Stream!.UnfilteredValue)
                .ToList();
            foreach (var font in new[] { "NotoSans-Regular.ttf", "NotoSans-Bold.ttf" })
            {
                var original = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", font));
                Assert.Contains(streams, stream => stream.AsSpan().SequenceEqual(original));
            }
        }
    }

    [Fact]
    public void Pdf_PaginatesLongCzechReports()
    {
        // The resolver is installed when the API host starts.
        using var client = Client();
        var workerId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var rows = Enumerable.Range(1, 120).Select(index =>
            new ReportRow(new DateOnly(2024, 2, 1), workerId, customerId, "Ž", "Žluťoučký klient",
                $"Položka {index}: ověření českých znaků a delšího textu.", 1.25m)).ToList();
        using var pdf = PdfDocument.Open(MonthlyPdf.Create("Příklad s.r.o.", "Jiří", new DateOnly(2024, 2, 1), rows));
        Assert.True(pdf.NumberOfPages > 1);
        var allText = string.Join("\n", pdf.GetPages().Select(page => ContentOrderTextExtractor.GetText(page)));
        Assert.Contains("Položka 120", allText);
        Assert.Contains("150", allText);
    }

    [CollectionDefinition("API", DisableParallelization = true)]
    public sealed class ApiCollection;

    [Fact]
    public void Pdf_PreservesMultilineDescriptionsAcrossPages()
    {
        using var client = Client();
        var description = string.Join("\n", Enumerable.Repeat("Česká řádka", 130)) + "\nKonec-ČŽ";
        var workerId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        using var pdf = PdfDocument.Open(MonthlyPdf.Create("Příklad", "Jiří", new DateOnly(2024, 2, 1),
            [new ReportRow(new DateOnly(2024, 2, 1), workerId, customerId, "Ž", "Žluťoučký klient",
                description, 2.5m)]));
        Assert.True(pdf.NumberOfPages > 1);
        var text = string.Join("\n", pdf.GetPages().Select(page => ContentOrderTextExtractor.GetText(page)));
        Assert.Contains("Konec-ČŽ", text);
        Assert.Contains("Celkem", text);
        Assert.Contains("2,5", text);
        Assert.Contains("Schválil:", text);
        Assert.Contains("Dne:", text);
    }

    [Fact]
    public void Pdf_AggregatesOnlyExactDescriptionsForSameDayCustomerAndWorker()
    {
        using var client = Client();
        var date = new DateOnly(2024, 2, 20);
        var nextDay = date.AddDays(1);
        var worker = Guid.NewGuid();
        var otherWorker = Guid.NewGuid();
        var firstCustomer = Guid.NewGuid();
        var secondCustomer = Guid.NewGuid();
        const string sameTask = "#272: Kontrola dílu";
        var rows = new[]
        {
            new ReportRow(date, worker, firstCustomer, "F", "Vzorová společnost s.r.o.", sameTask, 6.5m,
                "Vzorová společnost – akciová společnost"),
            new ReportRow(date, worker, firstCustomer, "F", "Vzorová společnost s.r.o.", sameTask, 1.75m,
                "Vzorová společnost – akciová společnost"),
            new ReportRow(date, worker, firstCustomer, "F", "Vzorová společnost s.r.o.", "#272: Jiný přesný popis", 1.25m,
                "Vzorová společnost – akciová společnost"),
            new ReportRow(nextDay, worker, firstCustomer, "F", "Vzorová společnost s.r.o.", sameTask, 2m,
                "Vzorová společnost – akciová společnost"),
            new ReportRow(date, worker, secondCustomer, "G", "Testovací firma s.r.o.", sameTask, 3m),
            new ReportRow(date, otherWorker, firstCustomer, "F", "Vzorová společnost s.r.o.", sameTask, 4m)
        };

        var aggregated = MonthlyPdf.AggregateRows(rows);
        Assert.Equal(5, aggregated.Count);
        Assert.Equal(8.25m, aggregated.Single(row =>
            row.Date == date && row.UserId == worker && row.CustomerId == firstCustomer && row.Description == sameTask).Hours);
        Assert.Equal(18.5m, aggregated.Sum(row => row.Hours));

        using var pdf = PdfDocument.Open(MonthlyPdf.Create("Více zákazníků", "Jan Novák", date, rows));
        var text = string.Join("\n", pdf.GetPages().Select(page => ContentOrderTextExtractor.GetText(page)));
        Assert.Equal(4, text.Split(sameTask, StringSplitOptions.None).Length - 1);
        Assert.Equal(2, text.Split("20. 2. 2024", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, text.Split("21. 2. 2024", StringSplitOptions.None).Length - 1);
        var normalizedText = NormalizePdfText(text);
        Assert.Contains("Vzorová společnost – akciová společnost", normalizedText);
        Assert.Contains("Testovací firma s.r.o.", normalizedText);
        Assert.Contains("Dodavatel: Jan Novák", normalizedText);
        Assert.Contains("Celkem za všechny zákazníky 18,5", normalizedText);
        Assert.DoesNotContain("Klient", text);
        Assert.DoesNotContain("8:15", text);
        Assert.DoesNotContain("15:30", text);
        var rtf = RtfText(MonthlyPdf.CreateRtf("Více zákazníků", "Jan Novák", date, rows));
        Assert.Contains("Vzorová společnost – akciová společnost", rtf);
        Assert.Contains("Testovací firma s.r.o.", rtf);
        Assert.Contains("18,5", rtf);
        Assert.Matches(@"Celkem za všechny zákazníky\\cell.*?18,5\\cell", rtf);
        Assert.Contains("8,25", rtf);
        Assert.Contains("Schválil:", rtf);
        Assert.Contains("Dne:", rtf);
        Assert.DoesNotContain("Klient", rtf);
        Assert.Equal(4, rtf.Split(sameTask, StringSplitOptions.None).Length - 1);
    }
}

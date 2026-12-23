using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VykazPrace.Api;

namespace VykazPrace.Tests;

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class DataRecoveryApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task RestoreRequiresConfirmationAndRollsBackOnFailure()
    {
        using var admin = factory.CreateClient();
        await Login(admin, "admin", ApiFactory.Password);

        var customerResponse = await Send(admin, HttpMethod.Post, "/api/admin/customers",
            new { name = "Vzorová, společnost", officialName = "Vzorová společnost s.r.o.", alias = "F" });
        Assert.Equal(HttpStatusCode.Created, customerResponse.StatusCode);
        var customer = (await customerResponse.Content.ReadFromJsonAsync<Customer>())!;
        var workerResponse = await Send(admin, HttpMethod.Post, "/api/admin/users",
            new { username = "worker", displayName = "Žofie Šťastná", password = ApiFactory.Password });
        Assert.Equal(HttpStatusCode.Created, workerResponse.StatusCode);
        var worker = (await workerResponse.Content.ReadFromJsonAsync<UserView>())!;
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put,
            $"/api/admin/workers/{worker.Id}/customers", new { customerIds = new[] { customer.Id } })).StatusCode);
        using var workerClient = factory.CreateClient();
        await Login(workerClient, worker.Username, ApiFactory.Password);
        var orderResponse = await Send(admin, HttpMethod.Post, "/api/admin/orders",
            new WorkOrderInput(customer.Id, "REC-001", "Obnova dat", 2_500m, Approved: true));
        Assert.Equal(HttpStatusCode.Created, orderResponse.StatusCode);
        var order = (await orderResponse.Content.ReadFromJsonAsync<WorkOrderView>())!;
        var profilePhoto = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADUlEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");
        Assert.Equal(HttpStatusCode.NoContent,
            (await UploadPhoto(workerClient, profilePhoto)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(workerClient, HttpMethod.Post, "/api/entries/",
            new EntryInput(new DateOnly(2024, 2, 20), customer.Id, "Úkol, \"#272\"\r\nČeský popis.", 2.5m,
            StartTime: new TimeOnly(8, 0), EndTime: new TimeOnly(10, 30),
            WorkOrderId: order.Id, IsNonBillable: true))).StatusCode);

        var export = await admin.GetAsync("/api/admin/data/export");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var archiveBytes = await export.Content.ReadAsByteArrayAsync();
        var originalBundle = DataRecoveryBundleArchive.Read(archiveBytes);
        Assert.Contains(originalBundle.WorkOrders, item => item.Id == order.Id);
        Assert.Equal(order.Id, Assert.Single(originalBundle.Entries).WorkOrderId);
        Assert.True(Assert.Single(originalBundle.Entries).IsNonBillable);
        var exportedPhoto = Assert.Single(originalBundle.Users, user => user.Username == worker.Username);
        Assert.Equal("image/png", exportedPhoto.ProfilePhotoContentType);
        Assert.Equal(Convert.ToBase64String(profilePhoto), exportedPhoto.ProfilePhotoBase64);
        var largeEntries = Enumerable.Range(0, 64).Select(_ => new RecoveryEntry(Guid.NewGuid(), worker.Id,
            customer.Id, new DateOnly(2024, 2, 20), Convert.ToHexString(RandomNumberGenerator.GetBytes(900)),
            1m, null, null, null, 0m, DateTimeOffset.UtcNow, Guid.NewGuid())).ToArray();
        archiveBytes = DataRecoveryBundleArchive.Write(originalBundle with
        {
            Entries = originalBundle.Entries.Concat(largeEntries).ToArray()
        });
        Assert.True(archiveBytes.Length > 32_768);
        var archiveText = Encoding.UTF8.GetString(archiveBytes);
        Assert.DoesNotContain("passwordHash", archiveText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("securityStamp", archiveText, StringComparison.OrdinalIgnoreCase);

        var addedCustomer = await Send(admin, HttpMethod.Post, "/api/admin/customers",
            new { name = "Pozdější zákazník", alias = "P" });
        Assert.Equal(HttpStatusCode.Created, addedCustomer.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Upload(admin, archiveBytes, "/api/admin/data/import",
                "NEPOTVRZENO")).StatusCode);
        Assert.Equal(2, await CustomerCount());

        var preview = await Upload(admin, archiveBytes, "/api/admin/data/import/preview");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var previewJson = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, previewJson.GetProperty("counts").GetProperty("customers").GetInt32());
        Assert.Equal(65, previewJson.GetProperty("counts").GetProperty("entries").GetInt32());

        var invalidArchive = ReplaceEntry(archiveBytes, "entries.csv", text =>
            text.Replace(customer.Id.ToString(), Guid.NewGuid().ToString(), StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Upload(admin, invalidArchive, "/api/admin/data/import/preview")).StatusCode);
        Assert.Equal(2, await CustomerCount());

        var restored = await Upload(admin, archiveBytes, "/api/admin/data/import",
            DataRecoveryBundleArchive.ConfirmationPhrase);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(1, await CustomerCount());
        using (var scope = factory.Services.CreateScope())
        {
            var restoredCustomer = await scope.ServiceProvider.GetRequiredService<AppDb>().Customers.SingleAsync();
            Assert.Equal("Vzorová společnost s.r.o.", restoredCustomer.OfficialName);
            Assert.Equal(order.Id, await scope.ServiceProvider.GetRequiredService<AppDb>().Entries
                .Where(entry => entry.Description.StartsWith("Úkol,")).Select(entry => entry.WorkOrderId)
                .SingleAsync());
            Assert.True(await scope.ServiceProvider.GetRequiredService<AppDb>().Entries
                .Where(entry => entry.Description.StartsWith("Úkol,")).Select(entry => entry.IsNonBillable)
                .SingleAsync());
        }
        Assert.Equal(65, await EntryCount());
        Assert.Equal(2, await UserCount());
        Assert.Equal(1, await OrderCount());
        var preRestoreArchive = Assert.Single(Directory.GetFiles(factory.BackupPath, "*.zip"));
        var preRestoreBundle = DataRecoveryBundleArchive.Read(await File.ReadAllBytesAsync(preRestoreArchive));
        Assert.Equal(2, preRestoreBundle.Counts.Customers);
        Assert.Equal(1, preRestoreBundle.Counts.Entries);
        Assert.Equal(HttpStatusCode.Unauthorized, (await workerClient.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/auth/me")).StatusCode);
        using (var workerScope = factory.Services.CreateScope())
        {
            var restoredWorker = await workerScope.ServiceProvider.GetRequiredService<AppDb>().Users
                .SingleAsync(user => user.Username == worker.Username);
            Assert.Equal("image/png", restoredWorker.ProfilePhotoContentType);
            Assert.Equal(profilePhoto, restoredWorker.ProfilePhoto);
        }

        await Send(admin, HttpMethod.Post, "/api/admin/customers",
            new { name = "Po obnově", alias = "A" });
        await AddFailingEntryTrigger();
        try
        {
            var failed = await Upload(admin, archiveBytes, "/api/admin/data/import",
                DataRecoveryBundleArchive.ConfirmationPhrase);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal(2, await CustomerCount());
            Assert.Equal(65, await EntryCount());
            Assert.Equal(2, await UserCount());
            Assert.Equal(2, Directory.GetFiles(factory.BackupPath, "*.zip").Length);
        }
        finally
        {
            await RemoveFailingEntryTrigger();
        }

        using var adminAfter = factory.CreateClient();
        await Login(adminAfter, "admin", ApiFactory.Password);
        Assert.Equal(HttpStatusCode.OK, (await adminAfter.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task DataRecoveryEndpointsRequireSuperAdmin()
    {
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/admin/data/export")).StatusCode);

        using var admin = factory.CreateClient();
        await Login(admin, "admin", ApiFactory.Password);
        var workerResponse = await Send(admin, HttpMethod.Post, "/api/admin/users",
            new { username = "worker-permissions", displayName = "Pracovník", password = ApiFactory.Password });
        var worker = (await workerResponse.Content.ReadFromJsonAsync<UserView>())!;

        using var workerClient = factory.CreateClient();
        await Login(workerClient, worker.Username, ApiFactory.Password);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await workerClient.GetAsync("/api/admin/data/export")).StatusCode);
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path,
        object? body = null)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    private static async Task Login(HttpClient client, string username, string password)
    {
        var response = await Send(client, HttpMethod.Post, "/api/auth/login", new { username, password });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> Upload(HttpClient client, byte[] bytes, string path,
        string? confirmation = null)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(bytes), "file", "backup.zip");
        if (confirmation is not null) content.Add(new StringContent(confirmation), "confirmation");
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> UploadPhoto(HttpClient client, byte[] bytes)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var content = new MultipartFormDataContent();
        var photo = new ByteArrayContent(bytes);
        photo.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        content.Add(photo, "photo", "profile.png");
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/auth/photo") { Content = content };
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
        return await client.SendAsync(request);
    }

    private async Task<int> CustomerCount()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDb>().Customers.CountAsync();
    }

    private async Task<int> EntryCount()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDb>().Entries.CountAsync();
    }

    private async Task<int> OrderCount()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDb>().WorkOrders.CountAsync();
    }

    private async Task<int> UserCount()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDb>().Users.CountAsync();
    }

    private async Task AddFailingEntryTrigger()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE OR REPLACE FUNCTION test_reject_entry_restore() RETURNS trigger
            LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'intentional test failure'; END; $$
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER test_reject_entry_restore BEFORE INSERT ON "Entries"
            FOR EACH ROW EXECUTE FUNCTION test_reject_entry_restore()
            """);
    }

    private async Task RemoveFailingEntryTrigger()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        await db.Database.ExecuteSqlRawAsync("""
            DROP TRIGGER IF EXISTS test_reject_entry_restore ON "Entries"
            """);
        await db.Database.ExecuteSqlRawAsync("DROP FUNCTION IF EXISTS test_reject_entry_restore()");
    }

    private static byte[] ReplaceEntry(byte[] archiveBytes, string name, Func<string, string> update)
    {
        using var sourceMemory = new MemoryStream(archiveBytes);
        using var source = new System.IO.Compression.ZipArchive(sourceMemory, System.IO.Compression.ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var destination = new System.IO.Compression.ZipArchive(output,
                   System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var item in source.Entries)
            {
                var entry = destination.CreateEntry(item.FullName);
                using var reader = new StreamReader(item.Open(), Encoding.UTF8);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                var text = reader.ReadToEnd();
                writer.Write(item.FullName == name ? update(text) : text);
            }
        }
        return output.ToArray();
    }
}

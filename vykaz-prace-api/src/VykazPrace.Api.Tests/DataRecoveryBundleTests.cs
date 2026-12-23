using System.IO.Compression;
using System.Text;
using VykazPrace.Api;

namespace VykazPrace.Tests;

public sealed class DataRecoveryBundleTests
{
    [Fact]
    public void CsvBundle_RoundTripsUtf8AndEscapedMultilineFieldsWithoutCredentials()
    {
        var customer = new RecoveryCustomer(Guid.NewGuid(), "Vzorová, \"společnost\"", "F", true,
            "Vzorová společnost – akciová společnost");
        var photo = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADUlEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");
        var worker = new RecoveryUser(Guid.NewGuid(), "worker", "Žofie Šťastná", "Worker", true,
            "image/png", Convert.ToBase64String(photo));
        var order = new RecoveryOrder(Guid.NewGuid(), customer.Id, "OBJ-001", "Doplnění reportu", 12_500m,
            true, true, DateTimeOffset.UtcNow, Guid.NewGuid());
        var entry = new RecoveryEntry(Guid.NewGuid(), worker.Id, customer.Id, new DateOnly(2024, 2, 20),
            "Úkol, \"#272\"\r\nPříliš žluťoučký kůň.", 7.25m, new TimeOnly(8, 15), new TimeOnly(15, 30),
            7.25m, 0m, DateTimeOffset.Parse("2024-02-20T15:30:00+01:00"), Guid.NewGuid(), order.Id, true);
        var bundle = new DataRecoveryBundle(DateTimeOffset.UtcNow, [customer], [worker],
            [new RecoveryWorkerCustomerAssignment(worker.Id, customer.Id)], [], [entry], [order]);

        var restored = DataRecoveryBundleArchive.Read(DataRecoveryBundleArchive.Write(bundle));

        Assert.Equal(customer, Assert.Single(restored.Customers));
        Assert.Equal(worker, Assert.Single(restored.Users));
        Assert.Equal(order, Assert.Single(restored.WorkOrders));
        Assert.Equal(entry, Assert.Single(restored.Entries));
        Assert.Equal(customer.OfficialName, Assert.Single(restored.Customers).OfficialName);
        DataRecoveryBundleArchive.Validate(restored, []);
        var csv = ReadEntry(DataRecoveryBundleArchive.Write(bundle), "entries.csv");
        Assert.Contains("\"Úkol, \"\"#272\"\"\r\nPříliš žluťoučký kůň.\"", csv);
        Assert.DoesNotContain("passwordHash", csv, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("securityStamp", csv, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CsvBundle_ReadsLegacyUsersWithoutProfilePhoto()
    {
        var worker = new RecoveryUser(Guid.NewGuid(), "worker", "Žofie Šťastná", "Worker", true);
        var bundle = new DataRecoveryBundle(DateTimeOffset.UtcNow, [], [worker], [], [], []);
        var legacyArchive = RewriteEntry(DataRecoveryBundleArchive.Write(bundle), "users.csv", text =>
            string.Join("\r\n", text.TrimEnd('\r', '\n').Split("\r\n")
                .Select(line => string.Join(',', line.Split(',').Take(5)))) + "\r\n");

        var restored = DataRecoveryBundleArchive.Read(legacyArchive);

        var restoredUser = Assert.Single(restored.Users);
        Assert.Null(restoredUser.ProfilePhotoContentType);
        Assert.Null(restoredUser.ProfilePhotoBase64);
    }

    [Fact]
    public void CsvBundle_ReadsLegacyCustomerRowsWithoutOfficialName()
    {
        var customer = new RecoveryCustomer(Guid.NewGuid(), "Vzorová firma", "F", true,
            "Vzorová společnost s.r.o.");
        var bundle = new DataRecoveryBundle(DateTimeOffset.UtcNow, [customer], [], [], [], []);
        var legacyArchive = RewriteEntry(DataRecoveryBundleArchive.Write(bundle), "customers.csv", text =>
            string.Join("\r\n", text.TrimEnd('\r', '\n').Split("\r\n")
                .Select(line => string.Join(',', line.Split(',').Take(4)))) + "\r\n");

        var restored = DataRecoveryBundleArchive.Read(legacyArchive);

        Assert.Null(Assert.Single(restored.Customers).OfficialName);
    }

    [Fact]
    public void CsvBundle_ReadsVersionOneWithoutOrdersAsHistoricalData()
    {
        var customer = new RecoveryCustomer(Guid.NewGuid(), "Historický zákazník", "H", true);
        var worker = new RecoveryUser(Guid.NewGuid(), "historic-worker", "Historický pracovník", "Worker", true);
        var bundle = new DataRecoveryBundle(DateTimeOffset.UtcNow, [customer], [worker], [], [], []);
        var restored = DataRecoveryBundleArchive.Read(CreateVersionOneArchive(
            DataRecoveryBundleArchive.Write(bundle)));

        Assert.Single(restored.Customers);
        Assert.Single(restored.Users);
        Assert.Empty(restored.WorkOrders);
        Assert.Empty(restored.Entries);
    }

    [Fact]
    public void CsvBundle_ReadsVersionTwoEntriesAsBillable()
    {
        var entry = new RecoveryEntry(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2024, 2, 20),
            "Estimace", 1m, null, null, null, 0m, DateTimeOffset.UtcNow, Guid.NewGuid(), null, true);
        var bundle = new DataRecoveryBundle(DateTimeOffset.UtcNow, [], [], [], [], [entry]);
        var archive = RewriteEntry(DataRecoveryBundleArchive.Write(bundle), "manifest.json", text =>
            text.Replace("\"version\":3", "\"version\":2", StringComparison.Ordinal));
        archive = RewriteEntry(archive, "entries.csv", text => text
            .Replace(",isNonBillable\r\n", "\r\n", StringComparison.Ordinal)
            .Replace(",true\r\n", "\r\n", StringComparison.Ordinal));

        Assert.False(Assert.Single(DataRecoveryBundleArchive.Read(archive).Entries).IsNonBillable);
    }

    [Fact]
    public void Validation_RejectsMissingForeignKeysAndUnsupportedManifestVersions()
    {
        var customer = new RecoveryCustomer(Guid.NewGuid(), "Vzorová firma", "F", true);
        var worker = new RecoveryUser(Guid.NewGuid(), "worker", "David Worker", "Worker", true);
        var entry = new RecoveryEntry(Guid.NewGuid(), worker.Id, customer.Id, new DateOnly(2024, 2, 20),
            "Práce", 1m, null, null, null, 0m, DateTimeOffset.UtcNow, Guid.NewGuid());
        var bundle = new DataRecoveryBundle(DateTimeOffset.UtcNow, [customer], [worker], [], [], [entry]);
        var invalidForeignKey = bundle with
        {
            Entries = [entry with { CustomerId = Guid.NewGuid() }]
        };

        Assert.Throws<DataRecoveryException>(() => DataRecoveryBundleArchive.Validate(invalidForeignKey, []));

        var archive = DataRecoveryBundleArchive.Write(bundle);
        var invalidVersion = RewriteEntry(archive, "manifest.json", text =>
            text.Replace("\"version\":3", "\"version\":999", StringComparison.Ordinal));
        Assert.Throws<DataRecoveryException>(() => DataRecoveryBundleArchive.Read(invalidVersion));
    }

    private static string ReadEntry(byte[] archiveBytes, string name)
    {
        using var input = new MemoryStream(archiveBytes);
        using var archive = new ZipArchive(input, ZipArchiveMode.Read);
        using var reader = new StreamReader(archive.GetEntry(name)!.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static byte[] RewriteEntry(byte[] archiveBytes, string name, Func<string, string> update)
    {
        using var input = new MemoryStream(archiveBytes);
        using var source = new ZipArchive(input, ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var destination = new ZipArchive(output, ZipArchiveMode.Create, true))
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

    private static byte[] CreateVersionOneArchive(byte[] archiveBytes)
    {
        using var input = new MemoryStream(archiveBytes);
        using var source = new ZipArchive(input, ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var destination = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            foreach (var item in source.Entries.Where(entry => entry.FullName != "orders.csv"))
            {
                var entry = destination.CreateEntry(item.FullName);
                using var reader = new StreamReader(item.Open(), Encoding.UTF8);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                var text = reader.ReadToEnd();
                if (item.FullName == "manifest.json")
                    text = text.Replace("\"version\":3", "\"version\":1", StringComparison.Ordinal)
                        .Replace(",\"orders.csv\":0", "", StringComparison.Ordinal);
                else if (item.FullName == "entries.csv")
                    text = text.Replace(",workOrderId,isNonBillable\r\n", "\r\n", StringComparison.Ordinal);
                writer.Write(text);
            }
        }
        return output.ToArray();
    }
}

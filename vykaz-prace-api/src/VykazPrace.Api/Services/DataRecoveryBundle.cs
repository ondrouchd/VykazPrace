using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VykazPrace.Api;

public sealed record RecoveryCustomer(Guid Id, string Name, string Alias, bool Active, string? OfficialName = null);
public sealed record RecoveryUser(Guid Id, string Username, string DisplayName, string Role, bool Active,
    string? ProfilePhotoContentType = null, string? ProfilePhotoBase64 = null);
public sealed record RecoveryWorkerCustomerAssignment(Guid WorkerId, Guid CustomerId);
public sealed record RecoveryControllerWorkerAssignment(Guid ControllerId, Guid WorkerId);
public sealed record RecoveryOrder(Guid Id, Guid CustomerId, string Number, string Task, decimal EstimatedPrice,
    bool Approved, bool Active, DateTimeOffset CreatedAt, Guid Version);
public sealed record RecoveryEntry(Guid Id, Guid UserId, Guid CustomerId, DateOnly Date, string Description,
    decimal Hours, TimeOnly? StartTime, TimeOnly? EndTime, decimal? CalculatedHours, decimal ExtraHours,
    DateTimeOffset CreatedAt, Guid Version, Guid? WorkOrderId = null, bool IsNonBillable = false);

public sealed record DataRecoveryBundle(DateTimeOffset ExportedAt,
    IReadOnlyList<RecoveryCustomer> Customers,
    IReadOnlyList<RecoveryUser> Users,
    IReadOnlyList<RecoveryWorkerCustomerAssignment> WorkerCustomerAssignments,
    IReadOnlyList<RecoveryControllerWorkerAssignment> ControllerWorkerAssignments,
    IReadOnlyList<RecoveryEntry> Entries,
    IReadOnlyList<RecoveryOrder>? Orders = null)
{
    public IReadOnlyList<RecoveryOrder> WorkOrders => Orders ?? [];
    public DataRecoveryCounts Counts => new(Customers.Count, Users.Count, WorkerCustomerAssignments.Count,
        ControllerWorkerAssignments.Count, Entries.Count, WorkOrders.Count);
}

public sealed record DataRecoveryCounts(int Customers, int Users, int WorkerCustomerAssignments,
    int ControllerWorkerAssignments, int Entries, int Orders = 0);

public sealed class DataRecoveryException(string message) : Exception(message);

public static class DataRecoveryBundleArchive
{
    public const int MaxBundleBytes = 64 * 1024 * 1024;
    public const int MaxRequestBytes = MaxBundleBytes + 1024 * 1024;
    public const string ConfirmationPhrase = "NAHRADIT VŠECHNA DATA";
    private const string Format = "VykazPrace.CsvBackup";
    private const int LegacyVersion = 1;
    private const int PreviousVersion = 2;
    private const int Version = 3;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly string[] FileNames =
    [
        "customers.csv",
        "users.csv",
        "worker-customer-assignments.csv",
        "controller-worker-assignments.csv",
        "orders.csv",
        "entries.csv"
    ];
    private static readonly string[] LegacyFileNames = FileNames.Where(name => name != "orders.csv").ToArray();

    public static byte[] Write(DataRecoveryBundle bundle)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true, StrictUtf8))
        {
            WriteCsv(archive, "customers.csv",
                ["id", "name", "alias", "active", "officialName"],
                bundle.Customers.Select(row => new[]
                {
                    row.Id.ToString(), row.Name, row.Alias, Bool(row.Active), row.OfficialName ?? ""
                }));
            WriteCsv(archive, "users.csv",
                ["id", "username", "displayName", "role", "active", "profilePhotoContentType", "profilePhotoBase64"],
                bundle.Users.Select(row => new[]
                {
                    row.Id.ToString(), row.Username, row.DisplayName, row.Role, Bool(row.Active),
                    row.ProfilePhotoContentType ?? "", row.ProfilePhotoBase64 ?? ""
                }));
            WriteCsv(archive, "worker-customer-assignments.csv",
                ["workerId", "customerId"],
                bundle.WorkerCustomerAssignments.Select(row => new[]
                {
                    row.WorkerId.ToString(), row.CustomerId.ToString()
                }));
            WriteCsv(archive, "controller-worker-assignments.csv",
                ["controllerId", "workerId"],
                bundle.ControllerWorkerAssignments.Select(row => new[]
                {
                    row.ControllerId.ToString(), row.WorkerId.ToString()
                }));
            WriteCsv(archive, "orders.csv",
                ["id", "customerId", "number", "task", "estimatedPrice", "approved", "active", "createdAt", "version"],
                bundle.WorkOrders.Select(row => new[]
                {
                    row.Id.ToString(), row.CustomerId.ToString(), row.Number, row.Task,
                    Decimal(row.EstimatedPrice), Bool(row.Approved), Bool(row.Active),
                    row.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                    row.Version.ToString()
                }));
            WriteCsv(archive, "entries.csv",
                ["id", "userId", "customerId", "date", "description", "hours", "startTime", "endTime",
                    "calculatedHours", "extraHours", "createdAt", "version", "workOrderId", "isNonBillable"],
                bundle.Entries.Select(row => new[]
                {
                    row.Id.ToString(), row.UserId.ToString(), row.CustomerId.ToString(),
                    row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), row.Description,
                    Decimal(row.Hours), Time(row.StartTime), Time(row.EndTime),
                    row.CalculatedHours is { } calculated ? Decimal(calculated) : "",
                    Decimal(row.ExtraHours), row.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                    row.Version.ToString(), row.WorkOrderId?.ToString() ?? "", Bool(row.IsNonBillable)
                }));

            var manifest = new Manifest(Format, Version, bundle.ExportedAt.ToUniversalTime(),
                new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["customers.csv"] = bundle.Customers.Count,
                    ["users.csv"] = bundle.Users.Count,
                    ["worker-customer-assignments.csv"] = bundle.WorkerCustomerAssignments.Count,
                    ["controller-worker-assignments.csv"] = bundle.ControllerWorkerAssignments.Count,
                    ["orders.csv"] = bundle.WorkOrders.Count,
                    ["entries.csv"] = bundle.Entries.Count
                });
            var manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Optimal);
            using var manifestStream = manifestEntry.Open();
            JsonSerializer.Serialize(manifestStream, manifest, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
        }
        if (output.Length > MaxBundleBytes)
            throw new DataRecoveryException("Záloha přesahuje povolenou velikost 64 MiB.");
        return output.ToArray();
    }

    public static DataRecoveryBundle Read(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length is 0 or > MaxBundleBytes)
            throw new DataRecoveryException("Záložní ZIP soubor je prázdný nebo překračuje povolenou velikost.");

        try
        {
            return ReadCore(bytes);
        }
        catch (DataRecoveryException)
        {
            throw;
        }
        catch (Exception exception) when (exception is InvalidDataException or DecoderFallbackException or
                                           JsonException or FormatException or ArgumentException or OverflowException or
                                           InvalidOperationException)
        {
            throw new DataRecoveryException("Záložní ZIP nebo CSV soubor má neplatný formát.");
        }
    }

    public static void Validate(DataRecoveryBundle bundle, IReadOnlyCollection<AppUser> preservedAdmins)
    {
        var usersById = new Dictionary<Guid, RecoveryUser>();
        var userNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in bundle.Users)
        {
            if (user.Id == Guid.Empty || !usersById.TryAdd(user.Id, user) ||
                user.Username.Length is < 3 or > 100 || !Validation.UsernamePattern().IsMatch(user.Username) ||
                user.DisplayName.Length is 0 or > 200 || string.IsNullOrWhiteSpace(user.DisplayName) ||
                user.DisplayName != user.DisplayName.Trim() ||
                user.Role is not ("SuperAdmin" or "Controller" or "Worker") ||
                !userNames.Add(user.Username))
                throw new DataRecoveryException("Záloha obsahuje neplatný nebo duplicitní uživatelský profil.");
            if ((user.ProfilePhotoContentType is null) != (user.ProfilePhotoBase64 is null))
                throw new DataRecoveryException("Záloha obsahuje neúplné údaje profilové fotografie.");
            if (user.ProfilePhotoBase64 is { } encodedPhoto)
            {
                byte[] photo;
                try
                {
                    photo = Convert.FromBase64String(encodedPhoto);
                }
                catch (FormatException)
                {
                    throw new DataRecoveryException("Záloha obsahuje neplatnou profilovou fotografii.");
                }
                if (photo.Length > ProfilePhotoValidator.MaxBytes ||
                    !ProfilePhotoValidator.TryGetContentType(photo, out var contentType) ||
                    contentType != user.ProfilePhotoContentType)
                    throw new DataRecoveryException("Záloha obsahuje neplatnou profilovou fotografii.");
            }
        }

        var preservedIds = preservedAdmins.Select(user => user.Id).ToHashSet();
        var preservedNames = preservedAdmins.Select(user => user.Username).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (bundle.Users.Any(user => user.Role != "SuperAdmin" &&
                                     (preservedIds.Contains(user.Id) || preservedNames.Contains(user.Username))))
            throw new DataRecoveryException("Záloha koliduje s místním účtem superadministrátora.");

        var customersById = new HashSet<Guid>();
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var customer in bundle.Customers)
        {
            if (customer.Id == Guid.Empty || !customersById.Add(customer.Id) ||
                customer.Name.Length is 0 or > 200 || string.IsNullOrWhiteSpace(customer.Name) ||
                customer.Name != customer.Name.Trim() ||
                customer.OfficialName is { } officialName &&
                    (officialName.Length is 0 or > 200 || string.IsNullOrWhiteSpace(officialName) ||
                     officialName != officialName.Trim()) ||
                Validation.Customer(new CustomerInput(customer.Name, customer.Alias)) is not null ||
                customer.Alias != customer.Alias.Trim() || !aliases.Add(customer.Alias))
                throw new DataRecoveryException("Záloha obsahuje neplatného nebo duplicitního zákazníka.");
        }

        var workerCustomerPairs = new HashSet<(Guid, Guid)>();
        foreach (var assignment in bundle.WorkerCustomerAssignments)
        {
            if (!usersById.TryGetValue(assignment.WorkerId, out var worker) || worker.Role != "Worker" ||
                !customersById.Contains(assignment.CustomerId) ||
                !workerCustomerPairs.Add((assignment.WorkerId, assignment.CustomerId)))
                throw new DataRecoveryException("Záloha obsahuje neplatné přiřazení pracovníka k zákazníkovi.");
        }

        var controllerWorkerPairs = new HashSet<(Guid, Guid)>();
        foreach (var assignment in bundle.ControllerWorkerAssignments)
        {
            if (!usersById.TryGetValue(assignment.ControllerId, out var controller) ||
                controller.Role != "Controller" ||
                !usersById.TryGetValue(assignment.WorkerId, out var worker) || worker.Role != "Worker" ||
                !controllerWorkerPairs.Add((assignment.ControllerId, assignment.WorkerId)))
                throw new DataRecoveryException("Záloha obsahuje neplatné přiřazení kontrolora k pracovníkovi.");
        }

        var ordersById = new Dictionary<Guid, RecoveryOrder>();
        var orderNumbers = new HashSet<(Guid, string)>();
        foreach (var order in bundle.WorkOrders)
        {
            if (order.Id == Guid.Empty || !ordersById.TryAdd(order.Id, order) ||
                !customersById.Contains(order.CustomerId) ||
                string.IsNullOrWhiteSpace(order.Number) || order.Number != order.Number.Trim() ||
                order.Number.Length > 100 ||
                string.IsNullOrWhiteSpace(order.Task) || order.Task != order.Task.Trim() || order.Task.Length > 500 ||
                order.EstimatedPrice <= 0 || !HasTwoDecimals(order.EstimatedPrice) ||
                !orderNumbers.Add((order.CustomerId, order.Number)) ||
                order.CreatedAt == default || order.Version == Guid.Empty)
                throw new DataRecoveryException("Záloha obsahuje neplatnou nebo duplicitní objednávku.");
        }

        var entryIds = new HashSet<Guid>();
        foreach (var entry in bundle.Entries)
        {
            if (entry.Id == Guid.Empty || !entryIds.Add(entry.Id) ||
                !usersById.TryGetValue(entry.UserId, out var worker) || worker.Role != "Worker" ||
                !customersById.Contains(entry.CustomerId) ||
                entry.Date < new DateOnly(2000, 1, 1) || entry.Date > Validation.Today(TimeProvider.System) ||
                string.IsNullOrWhiteSpace(entry.Description) || entry.Description.Length > 2000 ||
                entry.Description != entry.Description.Trim() ||
                entry.Hours is <= 0 or > 24 || !HasTwoDecimals(entry.Hours) ||
                entry.ExtraHours is < 0 or > 24 || !HasTwoDecimals(entry.ExtraHours) ||
                entry.CalculatedHours is { } calculated && (calculated is <= 0 or > 24 || !HasTwoDecimals(calculated)) ||
                (entry.StartTime is null) != (entry.EndTime is null) ||
                entry.StartTime is { } start && entry.EndTime is { } end && end <= start ||
                entry.WorkOrderId is { } workOrderId &&
                    (!ordersById.TryGetValue(workOrderId, out var entryOrder) ||
                     entryOrder.CustomerId != entry.CustomerId) ||
                entry.CreatedAt == default || entry.Version == Guid.Empty)
                throw new DataRecoveryException("Záloha obsahuje neplatný výkaz práce.");
        }
    }

    private static DataRecoveryBundle ReadCore(ReadOnlyMemory<byte> bytes)
    {
        using var input = new MemoryStream(bytes.ToArray(), false);
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, false, StrictUtf8);
        if (archive.Entries.Any(entry => entry.FullName.Contains('/') || entry.FullName.Contains('\\')))
            throw new DataRecoveryException("Záloha obsahuje neočekávané soubory.");

        var manifestBytes = ReadEntry(archive.GetEntry("manifest.json") ??
                                      throw new DataRecoveryException("Záloha neobsahuje manifest."), 1024 * 1024);
        var manifest = ReadManifest(manifestBytes);
        var expectedFiles = manifest.Version == LegacyVersion ? LegacyFileNames : FileNames;
        if (archive.Entries.Count != expectedFiles.Length + 1)
            throw new DataRecoveryException("Záloha obsahuje neočekávané soubory.");
        var names = archive.Entries.Select(entry => entry.FullName).ToArray();
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length ||
            !names.ToHashSet(StringComparer.Ordinal).SetEquals(expectedFiles.Append("manifest.json")))
            throw new DataRecoveryException("Záloha neobsahuje očekávané soubory.");

        var totalUncompressed = 0L;
        foreach (var entry in archive.Entries)
        {
            if (entry.Length > MaxBundleBytes || (totalUncompressed += entry.Length) > MaxBundleBytes * 2L)
                throw new DataRecoveryException("Záložní ZIP obsahuje příliš velká data.");
        }

        var customers = ReadRows(archive, "customers.csv", ["id", "name", "alias", "active", "officialName"],
            row => new RecoveryCustomer(ParseGuid(row[0]), row[1], row[2], ParseBool(row[3]),
                row.Length == 5 && row[4].Length > 0 ? row[4] : null),
            ["id", "name", "alias", "active"]);
        var users = ReadRows(archive, "users.csv",
            ["id", "username", "displayName", "role", "active", "profilePhotoContentType", "profilePhotoBase64"],
            row => new RecoveryUser(ParseGuid(row[0]), row[1], row[2], row[3], ParseBool(row[4]),
                row.Length == 7 && row[5].Length > 0 ? row[5] : null,
                row.Length == 7 && row[6].Length > 0 ? row[6] : null),
            ["id", "username", "displayName", "role", "active"]);
        var workerCustomerAssignments = ReadRows(archive, "worker-customer-assignments.csv",
            ["workerId", "customerId"],
            row => new RecoveryWorkerCustomerAssignment(ParseGuid(row[0]), ParseGuid(row[1])));
        var controllerWorkerAssignments = ReadRows(archive, "controller-worker-assignments.csv",
            ["controllerId", "workerId"],
            row => new RecoveryControllerWorkerAssignment(ParseGuid(row[0]), ParseGuid(row[1])));
        var orders = manifest.Version == LegacyVersion
            ? []
            : ReadRows(archive, "orders.csv",
                ["id", "customerId", "number", "task", "estimatedPrice", "approved", "active", "createdAt", "version"],
                row => new RecoveryOrder(ParseGuid(row[0]), ParseGuid(row[1]), row[2], row[3],
                    ParseDecimal(row[4]), ParseBool(row[5]), ParseBool(row[6]),
                    DateTimeOffset.Parse(row[7], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    ParseGuid(row[8])));
        var legacyEntryHeaders = new[]
        {
            "id", "userId", "customerId", "date", "description", "hours", "startTime", "endTime",
            "calculatedHours", "extraHours", "createdAt", "version"
        };
        var entryHeaders = new[]
        {
            "id", "userId", "customerId", "date", "description", "hours", "startTime", "endTime",
            "calculatedHours", "extraHours", "createdAt", "version", "workOrderId"
        };
        var currentEntryHeaders = entryHeaders.Append("isNonBillable").ToArray();
        var entries = ReadRows(archive, "entries.csv",
            manifest.Version == Version ? currentEntryHeaders : entryHeaders,
            row => new RecoveryEntry(ParseGuid(row[0]), ParseGuid(row[1]), ParseGuid(row[2]),
                DateOnly.ParseExact(row[3], "yyyy-MM-dd", CultureInfo.InvariantCulture), row[4],
                ParseDecimal(row[5]), ParseTime(row[6]), ParseTime(row[7]),
                row[8].Length == 0 ? null : ParseDecimal(row[8]), ParseDecimal(row[9]),
                DateTimeOffset.Parse(row[10], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                ParseGuid(row[11]), row.Length >= entryHeaders.Length && row[12].Length > 0
                    ? ParseGuid(row[12]) : null,
                row.Length == currentEntryHeaders.Length && ParseBool(row[13])),
            manifest.Version == LegacyVersion ? legacyEntryHeaders : null);

        var counts = new DataRecoveryBundle(DateTimeOffset.MinValue, customers, users,
            workerCustomerAssignments, controllerWorkerAssignments, entries, orders).Counts;
        var actualCounts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["customers.csv"] = counts.Customers,
            ["users.csv"] = counts.Users,
            ["worker-customer-assignments.csv"] = counts.WorkerCustomerAssignments,
            ["controller-worker-assignments.csv"] = counts.ControllerWorkerAssignments,
            ["orders.csv"] = counts.Orders,
            ["entries.csv"] = counts.Entries
        };
        if (manifest.Version == LegacyVersion) actualCounts.Remove("orders.csv");
        if (actualCounts.Any(item => manifest.RowCounts[item.Key] != item.Value))
            throw new DataRecoveryException("Počty řádků v záloze neodpovídají manifestu.");

        return new DataRecoveryBundle(manifest.ExportedAt, customers, users, workerCustomerAssignments,
            controllerWorkerAssignments, entries, orders);
    }

    private static Manifest ReadManifest(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            root.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() != 4 ||
            root.EnumerateObject().Count() != 4 ||
            !root.TryGetProperty("format", out var format) || format.GetString() != Format ||
            !root.TryGetProperty("version", out var version) ||
            version.GetInt32() is not (LegacyVersion or PreviousVersion or Version) ||
            !root.TryGetProperty("exportedAt", out var exportedAt) ||
            !root.TryGetProperty("rowCounts", out var rowCounts) || rowCounts.ValueKind != JsonValueKind.Object)
            throw new DataRecoveryException("Verze nebo struktura manifestu zálohy není podporována.");

        var versionNumber = version.GetInt32();
        var expectedFiles = versionNumber == LegacyVersion ? LegacyFileNames : FileNames;
        var countProperties = rowCounts.EnumerateObject().ToArray();
        if (countProperties.Length != expectedFiles.Length ||
            countProperties.Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() != expectedFiles.Length ||
            !countProperties.Select(property => property.Name).ToHashSet(StringComparer.Ordinal)
                .SetEquals(expectedFiles))
            throw new DataRecoveryException("Manifest zálohy neobsahuje očekávané počty CSV souborů.");
        var counts = countProperties.ToDictionary(property => property.Name, property =>
        {
            var count = property.Value.GetInt32();
            if (count < 0) throw new DataRecoveryException("Manifest zálohy obsahuje neplatný počet řádků.");
            return count;
        }, StringComparer.Ordinal);
        return new Manifest(Format, versionNumber, exportedAt.GetDateTimeOffset(), counts);
    }

    private static void WriteCsv(ZipArchive archive, string name, string[] headers,
        IEnumerable<string[]> rows)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, StrictUtf8, 1024, true) { NewLine = "\r\n" };
        writer.WriteLine(string.Join(',', headers.Select(Escape)));
        foreach (var row in rows) writer.WriteLine(string.Join(',', row.Select(Escape)));
    }

    private static IReadOnlyList<T> ReadRows<T>(ZipArchive archive, string name, string[] headers,
        Func<string[], T> parse, string[]? legacyHeaders = null)
    {
        var text = StrictUtf8.GetString(ReadEntry(archive.GetEntry(name)!, MaxBundleBytes));
        var rows = ParseCsv(text);
        var header = rows.Count == 0 ? [] : rows[0];
        var isLegacy = legacyHeaders is not null && header.SequenceEqual(legacyHeaders, StringComparer.Ordinal);
        if (rows.Count == 0 || !isLegacy && !header.SequenceEqual(headers, StringComparer.Ordinal))
            throw new DataRecoveryException($"Soubor {name} má neplatnou hlavičku.");
        var columnCount = isLegacy ? legacyHeaders!.Length : headers.Length;
        var result = new List<T>(rows.Count - 1);
        for (var index = 1; index < rows.Count; index++)
        {
            if (rows[index].Length != columnCount)
                throw new DataRecoveryException($"Soubor {name} obsahuje neplatný řádek.");
            try
            {
                result.Add(parse(rows[index]));
            }
            catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException)
            {
                throw new DataRecoveryException($"Soubor {name} obsahuje neplatný řádek.");
            }
        }
        return result;
    }

    private static List<string[]> ParseCsv(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var afterQuote = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        quoted = false;
                        afterQuote = true;
                    }
                }
                else
                {
                    field.Append(character);
                }
                continue;
            }

            if (afterQuote && character is not (',' or '\r' or '\n'))
                throw new DataRecoveryException("CSV obsahuje neplatné uvozovky.");
            if (character == '"' && field.Length == 0 && !afterQuote)
            {
                quoted = true;
                continue;
            }
            if (character == ',')
            {
                row.Add(field.ToString());
                field.Clear();
                afterQuote = false;
                continue;
            }
            if (character is '\r' or '\n')
            {
                row.Add(field.ToString());
                rows.Add(row.ToArray());
                row = [];
                field.Clear();
                afterQuote = false;
                if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                continue;
            }
            if (character == '"') throw new DataRecoveryException("CSV obsahuje neplatné uvozovky.");
            field.Append(character);
        }

        if (quoted) throw new DataRecoveryException("CSV obsahuje neukončený citovaný text.");
        if (field.Length > 0 || row.Count > 0 || afterQuote)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }
        return rows;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length > limit) throw new DataRecoveryException("Soubor v záloze překračuje povolenou velikost.");
        using var source = entry.Open();
        using var destination = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (destination.Length + read > limit)
                throw new DataRecoveryException("Soubor v záloze překračuje povolenou velikost.");
            destination.Write(buffer, 0, read);
        }
        return destination.ToArray();
    }

    private static string Escape(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : $"\"{value.Replace("\"", "\"\"")}\"";

    private static Guid ParseGuid(string value) =>
        Guid.TryParseExact(value, "D", out var parsed) ? parsed :
            throw new FormatException("Invalid identifier.");

    private static bool ParseBool(string value) =>
        bool.TryParse(value, out var parsed) ? parsed : throw new FormatException("Invalid boolean.");

    private static decimal ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new FormatException("Invalid decimal.");

    private static TimeOnly? ParseTime(string value) =>
        value.Length == 0 ? null :
            TimeOnly.TryParseExact(value, ["HH:mm:ss.fffffff", "HH:mm:ss"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                ? parsed
                : throw new FormatException("Invalid time.");

    private static bool HasTwoDecimals(decimal value) => decimal.Round(value, 2) == value;
    private static string Bool(bool value) => value ? "true" : "false";
    private static string Decimal(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Time(TimeOnly? value) =>
        value?.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture) ?? "";

    private sealed record Manifest(string Format, int Version, DateTimeOffset ExportedAt,
        Dictionary<string, int> RowCounts);
}

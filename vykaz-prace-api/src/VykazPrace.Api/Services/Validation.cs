using System.Security.Claims;
using System.Text.RegularExpressions;

namespace VykazPrace.Api;

public static partial class Validation
{
    public static Guid UserId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public static IResult Error(string message, int status = 400) =>
        Results.Problem(statusCode: status, title: message);

    public static string? Password(string? value) =>
        value is null || value.Length is < 12 or > 256 ? "Heslo musí mít 12 až 256 znaků." : null;

    public static DateOnly Today(TimeProvider clock) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow().UtcDateTime, "Europe/Prague"));

    public static string? Customer(CustomerInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 200)
            return "Vyplňte název zákazníka (nejvýše 200 znaků).";
        if (string.IsNullOrWhiteSpace(input.Alias) || !AliasPattern().IsMatch(input.Alias.Trim()))
            return "Alias musí mít 1 až 20 písmen, číslic, pomlček či podtržítek.";
        if (input.OfficialName?.Trim().Length > 200)
            return "Oficiální název může mít nejvýše 200 znaků.";
        return null;
    }

    public static string? Entry(EntryInput input, TimeProvider clock)
    {
        var today = Today(clock);
        if (input.Date < new DateOnly(2000, 1, 1) || input.Date > today)
            return "Datum práce musí být od roku 2000 a nesmí být v budoucnosti.";
        if (input.CustomerId == Guid.Empty) return "Vyberte zákazníka.";
        if (string.IsNullOrWhiteSpace(input.Description) || input.Description.Trim().Length > 2000)
            return "Vyplňte popis práce (nejvýše 2000 znaků).";
        if (input.StartTime is null || input.EndTime is null)
            return "Vyplňte čas začátku a konce práce.";
        if (input.EndTime.Value <= input.StartTime.Value)
            return "Čas konce musí být později než čas začátku v rámci stejného dne.";
        if (CalculatedHours(input.StartTime.Value, input.EndTime.Value) <= 0)
            return "Zadaný časový interval je příliš krátký.";
        if (input.ExtraHours < 0 || input.ExtraHours > 24 || decimal.Round(input.ExtraHours, 2) != input.ExtraHours)
            return "Extra hodiny musí být od 0 do 24, s nejvýše dvěma desetinnými místy.";
        if (CalculatedHours(input.StartTime.Value, input.EndTime.Value) + input.ExtraHours > 24)
            return "Součet odpracovaných a extra hodin nesmí překročit 24 hodin.";
        return null;
    }

    public static string? WorkOrder(WorkOrderInput input)
    {
        if (input.CustomerId == Guid.Empty) return "Vyberte zákazníka.";
        if (string.IsNullOrWhiteSpace(input.Number) || input.Number.Trim().Length > 100)
            return "Vyplňte číslo objednávky (nejvýše 100 znaků).";
        if (string.IsNullOrWhiteSpace(input.Task) || input.Task.Trim().Length > 500)
            return "Vyplňte název úkolu (nejvýše 500 znaků).";
        if (input.EstimatedPrice is <= 0 or > 999_999_999_999.99m ||
            decimal.Round(input.EstimatedPrice, 2) != input.EstimatedPrice)
            return "Zadejte odhad ceny vyšší než 0, nejvýše 999 999 999 999,99 Kč a se dvěma desetinnými místy.";
        return null;
    }

    public static decimal CalculatedHours(TimeOnly start, TimeOnly end) =>
        decimal.Round((decimal)(end - start).Ticks / TimeSpan.TicksPerHour, 2, MidpointRounding.AwayFromZero);

    public static string? ControllerTimeUpdate(ControllerTimeUpdateInput input)
    {
        if (input.StartTime is null || input.EndTime is null)
            return "Vyplňte čas začátku a konce práce.";
        if (input.EndTime <= input.StartTime)
            return "Čas konce musí být později než čas začátku v rámci stejného dne.";
        if (CalculatedHours(input.StartTime.Value, input.EndTime.Value) <= 0)
            return "Zadaný časový interval je příliš krátký.";
        return null;
    }

    public static string? ControllerExtraUpdate(decimal currentHours, decimal currentExtra, decimal extraHours)
    {
        if (extraHours < 0 || extraHours > 24 || decimal.Round(extraHours, 2) != extraHours)
            return "Extra hodiny musí být od 0 do 24, s nejvýše dvěma desetinnými místy.";
        var total = currentHours - currentExtra + extraHours;
        if (total is <= 0 or > 24)
            return "Celkový počet hodin po změně Extra musí být více než 0 a nejvýše 24.";
        return null;
    }

    public static string? CorrectedHours(decimal hours) =>
        hours is <= 0 or > 24 || decimal.Round(hours, 2) != hours
            ? "Zadejte více než 0 a nejvýše 24 hodin, s nejvýše dvěma desetinnými místy."
            : null;

    [GeneratedRegex(@"^[\p{L}\p{N}_-]{1,20}$")]
    private static partial Regex AliasPattern();

    [GeneratedRegex(@"^[a-z0-9._-]{3,100}$")]
    public static partial Regex UsernamePattern();
}

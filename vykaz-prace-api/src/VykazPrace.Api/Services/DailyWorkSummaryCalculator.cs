namespace VykazPrace.Api;

public static class DailyWorkSummaryCalculator
{
    public static IReadOnlyList<DailyWorkSummary> Calculate(IEnumerable<DailyWorkEntry> entries) =>
        entries.GroupBy(entry => new { entry.Date, entry.UserId })
            .Select(group => new DailyWorkSummary(group.Key.Date, group.Key.UserId, group.First().UserName,
                group.Sum(entry => entry.Hours)))
            .OrderBy(summary => summary.Date)
            .ThenBy(summary => summary.UserName, StringComparer.OrdinalIgnoreCase)
            .ToList();
}

using VykazPrace.Api;

namespace VykazPrace.Tests;

public sealed class DailyWorkSummaryCalculatorTests
{
    private static readonly DateOnly Day = new(2026, 11, 16);
    private static readonly Guid Worker = Guid.NewGuid();

    [Fact]
    public void Calculate_SumsReportedHoursAcrossProjectsEvenWhenTheirIntervalsOverlap()
    {
        var entries = new[]
        {
            new DailyWorkEntry(Day, Worker, "David", 16m),
            new DailyWorkEntry(Day, Worker, "David", 8m)
        };

        var summary = Assert.Single(DailyWorkSummaryCalculator.Calculate(entries));
        Assert.Equal(24m, summary.Hours);
    }

    [Fact]
    public void Calculate_SumsEffectiveHoursIncludingExtraAndCorrectionsAndAllowsOverflow()
    {
        var entries = new[]
        {
            new DailyWorkEntry(Day, Worker, "David", 8m),
            new DailyWorkEntry(Day, Worker, "David", 16m),
            new DailyWorkEntry(Day.AddDays(1), Worker, "David", 16m),
            new DailyWorkEntry(Day.AddDays(1), Worker, "David", 9m)
        };

        var summaries = DailyWorkSummaryCalculator.Calculate(entries);
        Assert.Equal(2, summaries.Count);
        Assert.Equal(24m, summaries[0].Hours);
        Assert.Equal(25m, summaries[1].Hours);
    }

    [Fact]
    public void Calculate_SeparatesWorkersAndDates()
    {
        var secondWorker = Guid.NewGuid();
        var entries = new[]
        {
            new DailyWorkEntry(Day, Worker, "David", 16m),
            new DailyWorkEntry(Day, secondWorker, "Lucie", 8m),
            new DailyWorkEntry(Day.AddDays(1), Worker, "David", 1.5m)
        };

        var summaries = DailyWorkSummaryCalculator.Calculate(entries);
        Assert.Equal(3, summaries.Count);
        Assert.Equal(16m, summaries.Single(summary => summary.Date == Day && summary.UserId == Worker).Hours);
        Assert.Equal(8m, summaries.Single(summary => summary.Date == Day && summary.UserId == secondWorker).Hours);
        Assert.Equal(1.5m, summaries.Single(summary => summary.Date == Day.AddDays(1)).Hours);
    }
}

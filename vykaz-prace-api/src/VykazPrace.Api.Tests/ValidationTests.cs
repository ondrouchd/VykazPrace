using Moq;
using VykazPrace.Api;

namespace VykazPrace.Tests;

[Trait("Category", "Unit")]
public sealed class ValidationTests
{
    private readonly Mock<TimeProvider> clock = new(MockBehavior.Strict);
    private readonly EntryInput valid = new(new DateOnly(2026, 10, 27), Guid.NewGuid(), "Oprava stroje", 7.5m,
        StartTime: new TimeOnly(8, 0), EndTime: new TimeOnly(15, 30));

    public ValidationTests()
    {
        clock.Setup(provider => provider.GetUtcNow()).Returns(new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(24.01)]
    [InlineData(1.001)]
    public void CorrectedHours_RejectsInvalidValues(decimal hours)
    {
        Assert.NotNull(Validation.CorrectedHours(hours));
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(1.25)]
    [InlineData(24)]
    public void CorrectedHours_AcceptsPositiveHoursUpTo24(decimal hours)
    {
        Assert.Null(Validation.CorrectedHours(hours));
    }

    [Fact]
    public void Entry_RequiresIncreasingTimesAndCalculatesRoundedDuration()
    {
        Assert.NotNull(Validation.Entry(valid with { EndTime = null }, clock.Object));
        Assert.NotNull(Validation.Entry(valid with { StartTime = new TimeOnly(15, 30) }, clock.Object));
        Assert.Equal(0.5m, Validation.CalculatedHours(new TimeOnly(8, 10), new TimeOnly(8, 40)));
        Assert.Equal(0.02m, Validation.CalculatedHours(new TimeOnly(8, 0), new TimeOnly(8, 1)));
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(24.01)]
    [InlineData(0.001)]
    [InlineData(16.01)]
    public void Entry_RejectsInvalidExtraOrTotalOver24Hours(decimal extraHours)
    {
        var input = extraHours == 16.01m
            ? valid with { StartTime = new TimeOnly(8, 0), EndTime = new TimeOnly(16, 0), ExtraHours = extraHours }
            : valid with { ExtraHours = extraHours };
        Assert.NotNull(Validation.Entry(input, clock.Object));
    }

    [Fact]
    public void Entry_AcceptsZeroOrValidExtraHours()
    {
        Assert.Null(Validation.Entry(valid with { ExtraHours = 0 }, clock.Object));
        Assert.Null(Validation.Entry(valid with { ExtraHours = 0.5m }, clock.Object));
    }

    [Fact]
    public void Entry_RejectsMissingCustomerAndBlankDescription()
    {
        Assert.NotNull(Validation.Entry(valid with { CustomerId = Guid.Empty }, clock.Object));
        Assert.NotNull(Validation.Entry(valid with { Description = " \t " }, clock.Object));
        Assert.NotNull(Validation.Entry(valid with { Description = new string('x', 2001) }, clock.Object));
    }

    [Fact]
    public void Entry_UsesPragueCalendarDateInsteadOfUtcDate()
    {
        clock.Setup(provider => provider.GetUtcNow()).Returns(new DateTimeOffset(2026, 10, 27, 23, 30, 0, TimeSpan.Zero));
        Assert.Null(Validation.Entry(valid with { Date = new DateOnly(2026, 10, 28) }, clock.Object));
        Assert.NotNull(Validation.Entry(valid with { Date = new DateOnly(2026, 10, 29) }, clock.Object));
        clock.Verify(provider => provider.GetUtcNow(), Times.Exactly(2));
    }

    [Fact]
    public void Today_UsesPragueAtMonthBoundary()
    {
        clock.Setup(provider => provider.GetUtcNow()).Returns(new DateTimeOffset(2026, 10, 31, 23, 30, 0, TimeSpan.Zero));
        Assert.Equal(new DateOnly(2026, 11, 1), Validation.Today(clock.Object));
    }

    [Fact]
    public void Entry_RejectsFutureAndUnsupportedHistoricDates()
    {
        Assert.NotNull(Validation.Entry(valid with { Date = new DateOnly(2026, 10, 28) }, clock.Object));
        Assert.NotNull(Validation.Entry(valid with { Date = new DateOnly(1999, 12, 31) }, clock.Object));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    public void Password_RejectsShortOrMissingPasswords(string? password) =>
        Assert.NotNull(Validation.Password(password));

    [Fact]
    public void Password_ValidatesBothLengthBoundaries()
    {
        Assert.Null(Validation.Password(new string('x', 12)));
        Assert.Null(Validation.Password(new string('x', 256)));
        Assert.NotNull(Validation.Password(new string('x', 257)));
    }

    [Theory]
    [InlineData("Vzorová firma", "G", true)]
    [InlineData("Česká firma", "Č-12_A", true)]
    [InlineData("", "G", false)]
    [InlineData("Vzorová firma", "", false)]
    [InlineData("Vzorová firma", "G F", false)]
    [InlineData("Vzorová firma", "<script>", false)]
    public void Customer_ValidatesNamesAndAliases(string name, string alias, bool expectedValid) =>
        Assert.Equal(expectedValid, Validation.Customer(new CustomerInput(name, alias)) is null);
}

using Saas.Documents.Domain.Common;

namespace Saas.Documents.UnitTests;

public sealed class Gmt6ClockTests
{
    [Theory]
    [InlineData("2026-11-22T10:00:00-06:00", 16)]
    [InlineData("2026-11-22T23:30:00-06:00", 5)]
    public void TryParseStrictGmt6_AcceptsValidOffset_AndNormalizesToUtc(string input, int expectedUtcHour)
    {
        Assert.True(Gmt6Clock.TryParseStrictGmt6(input, out var parsed));
        Assert.Equal(TimeSpan.Zero, parsed.Offset);
        Assert.Equal(expectedUtcHour, parsed.Hour);
    }

    [Theory]
    [InlineData("2026-11-22T10:00:00-05:00")]
    [InlineData("2026-11-22T10:00:00Z")]
    [InlineData("2026-11-22")]
    [InlineData("")]
    public void TryParseStrictGmt6_RejectsNonGmt6(string input)
    {
        Assert.False(Gmt6Clock.TryParseStrictGmt6(input, out _));
    }

    [Fact]
    public void ToUtcDayBounds_MapsFullGmt6DayToUtcHalfOpenRange()
    {
        var date = new DateOnly(2026, 11, 25);
        var (startUtc, endExclusiveUtc) = Gmt6Clock.ToUtcDayBounds(date, date);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 6, 0, 0, TimeSpan.Zero), startUtc);
        Assert.Equal(new DateTimeOffset(2026, 11, 26, 6, 0, 0, TimeSpan.Zero), endExclusiveUtc);
    }
}

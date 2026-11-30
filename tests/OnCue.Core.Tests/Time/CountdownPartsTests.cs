using OnCue.Core.Time;

namespace OnCue.Core.Tests.Time;

public class CountdownPartsTests
{
    [Theory]
    [InlineData(7, 32, 10, 0, 7, 33)]   // rounds up like an alarm clock
    [InlineData(7, 32, 0, 0, 7, 32)]    // exact minute stays
    [InlineData(0, 59, 1, 0, 1, 0)]     // 59:01 → 1 h 0 min
    [InlineData(0, 5, 0, 0, 0, 5)]
    public void Hours_and_minutes(int h, int m, int s, int expectedDays, int expectedHours, int expectedMinutes)
    {
        var parts = CountdownParts.From(new TimeSpan(h, m, s));
        Assert.Equal(expectedDays, parts.Days);
        Assert.Equal(expectedHours, parts.Hours);
        Assert.Equal(expectedMinutes, parts.Minutes);
        Assert.False(parts.IsPast);
    }

    [Fact]
    public void Days_drop_minutes()
    {
        var parts = CountdownParts.From(new TimeSpan(2, 4, 30, 0));
        Assert.Equal((2, 4, 0), (parts.Days, parts.Hours, parts.Minutes));
    }

    [Fact]
    public void Under_a_minute_counts_seconds()
    {
        var parts = CountdownParts.From(TimeSpan.FromSeconds(44.2));
        Assert.Equal(45, parts.Seconds);
        Assert.Equal(0, parts.Minutes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Zero_or_negative_is_past(int seconds)
    {
        Assert.True(CountdownParts.From(TimeSpan.FromSeconds(seconds)).IsPast);
    }

    [Fact]
    public void Refresh_gets_faster_as_the_target_approaches()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), CountdownParts.RefreshInterval(TimeSpan.FromHours(3)));
        Assert.Equal(TimeSpan.FromSeconds(5), CountdownParts.RefreshInterval(TimeSpan.FromMinutes(20)));
        Assert.Equal(TimeSpan.FromSeconds(1), CountdownParts.RefreshInterval(TimeSpan.FromSeconds(20)));
    }
}

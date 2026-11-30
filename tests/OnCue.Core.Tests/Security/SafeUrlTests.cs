using OnCue.Core.Security;

namespace OnCue.Core.Tests.Security;

public class SafeUrlTests
{
    [Theory]
    [InlineData("https://mobile-web.hr.nl/icalendar/calendar.ics?token=abc123", "mobile-web.hr.nl ••••")]
    [InlineData("webcal://p01-calendars.icloud.com/published/2/SECRET", "p01-calendars.icloud.com ••••")]
    [InlineData("WEBCAL://Example.com/x.ics", "example.com ••••")]
    [InlineData("https://user:pass@calendar.google.com/calendar/ical/x/private-y/basic.ics", "calendar.google.com ••••")]
    [InlineData("  https://outlook.office365.com/owa/calendar/a/b/calendar.ics  ", "outlook.office365.com ••••")]
    public void Masks_everything_but_the_host(string url, string expected)
    {
        Assert.Equal(expected, SafeUrl.Masked(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url token=abc123")]
    [InlineData("/relative/path?token=abc")]
    public void Unusable_input_never_leaks_anything(string? url)
    {
        Assert.Equal(SafeUrl.Mask, SafeUrl.Masked(url));
    }

    [Fact]
    public void Output_never_contains_the_token()
    {
        const string token = "s3cr3t-T0KEN";
        var masked = SafeUrl.Masked($"https://mobile-web.hr.nl/icalendar/calendar.ics?token={token}");
        Assert.DoesNotContain(token, masked, StringComparison.OrdinalIgnoreCase);
    }
}

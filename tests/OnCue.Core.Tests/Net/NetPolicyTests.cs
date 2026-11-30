using System.Net;
using OnCue.Core.Net;

namespace OnCue.Core.Tests.Net;

public class SubscriptionUrlTests
{
    [Theory]
    [InlineData("webcal://calendar.google.com/calendar/ical/x/private-y/basic.ics", "https://calendar.google.com/calendar/ical/x/private-y/basic.ics")]
    [InlineData("WEBCALS://p01-calendars.icloud.com/published/2/abc", "https://p01-calendars.icloud.com/published/2/abc")]
    [InlineData("  https://outlook.office365.com/owa/calendar/a/b/calendar.ics  ", "https://outlook.office365.com/owa/calendar/a/b/calendar.ics")]
    [InlineData("<https://example.com/feed.ics>", "https://example.com/feed.ics")]
    [InlineData("http://example.com/feed.ics", "http://example.com/feed.ics")]
    public void Normalises(string input, string expected)
    {
        Assert.Equal(UrlProblem.None, SubscriptionUrl.TryNormalize(input, out var uri));
        Assert.Equal(expected, uri!.AbsoluteUri);
    }

    [Theory]
    [InlineData(null, UrlProblem.Empty)]
    [InlineData("   ", UrlProblem.Empty)]
    [InlineData("not a link", UrlProblem.NotAUrl)]
    [InlineData("ftp://example.com/a.ics", UrlProblem.UnsupportedScheme)]
    [InlineData("file:///etc/passwd", UrlProblem.UnsupportedScheme)]
    [InlineData("https://example.com:8443/a.ics", UrlProblem.UnsupportedPort)]
    [InlineData("https://user:pass@example.com/a.ics", UrlProblem.HasCredentials)]
    public void Rejects(string? input, UrlProblem expected) => Assert.Equal(expected, SubscriptionUrl.TryNormalize(input, out _));

    [Theory]
    [InlineData("https://mobile-web.hr.nl/icalendar/calendar.ics?token=abcDEF123456", UrlProblem.None)]
    [InlineData("webcal://mobile-web.hr.nl/icalendar/calendar.ics?token=abc-DEF_123", UrlProblem.None)]
    [InlineData("https://mobile-web.hr.nl/icalendar/calendar.ics", UrlProblem.NotHrLink)]
    [InlineData("https://mobile-web.hr.nl/icalendar/calendar.ics?token=", UrlProblem.NotHrLink)]
    [InlineData("https://evil.example/icalendar/calendar.ics?token=abc", UrlProblem.NotHrLink)]
    [InlineData("https://mobile-web.hr.nl.evil.example/icalendar/calendar.ics?token=abc", UrlProblem.NotHrLink)]
    [InlineData("http://mobile-web.hr.nl/icalendar/calendar.ics?token=abc", UrlProblem.NotHrLink)]
    public void Hr_link_validation(string input, UrlProblem expected) => Assert.Equal(expected, SubscriptionUrl.ValidateHr(input, out _));

    [Theory]
    [InlineData("https://mobile-web.hr.nl/icalendar/calendar.ics?token=abc", true)]
    [InlineData("webcal://example.com/x", true)]
    [InlineData("https://example.com/cal.ics", true)]
    [InlineData("https://example.com/", false)]
    [InlineData("hello", false)]
    public void Clipboard_detection(string text, bool expected) => Assert.Equal(expected, SubscriptionUrl.LooksLikeCalendarLink(text));
}

public class AddressPolicyTests
{
    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("145.24.222.1")]
    [InlineData("1.1.1.1")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("2a00:1450:400e:80f::200e")]
    public void Public_addresses_are_allowed(string ip) => Assert.True(AddressPolicy.IsPublic(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.10.0.5")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.10")]
    [InlineData("169.254.169.254")]   // cloud metadata
    [InlineData("100.64.0.1")]        // CGNAT
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("198.18.0.1")]
    [InlineData("192.0.2.1")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456::1")]
    [InlineData("ff02::1")]
    [InlineData("::ffff:127.0.0.1")]  // IPv4-mapped loopback
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("64:ff9b::a00:1")]    // NAT64 of 10.0.0.1
    [InlineData("2001:db8::1")]
    [InlineData("2002:c0a8:0101::1")] // 6to4 of 192.168.1.1
    public void Private_and_special_addresses_are_blocked(string ip) => Assert.False(AddressPolicy.IsPublic(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.0")]
    [InlineData("100.128.0.1")]
    public void Range_boundaries(string ip) => Assert.True(AddressPolicy.IsPublic(IPAddress.Parse(ip)));
}

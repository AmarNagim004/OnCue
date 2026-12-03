using OnCue.Core.Calendars;

namespace OnCue.Core.Tests.Calendars;

public class DescriptionTextTests
{
    // Made up: shaped like a Teams invitation from an Outlook feed, with no real meeting ids or codes.
    private const string Invitation =
        "Microsoft Teams meeting\n" +
        "Join: https://teams.microsoft.com/meet/123456789?p=AbCdEfGh\n" +
        "Meeting ID: 123 456 789\n" +
        "\n" +
        "________________________________________________\n" +
        "Need help? <https://aka.ms/JoinTeamsMeeting?omkt=en-US> | System reference<https://teams.microsoft.com/l/meetup-join/19%3ameeting_abc%40thread.v2/0?context=%7b%22Tid%22%3a%22x%22%7d>\n" +
        "________________________________________________";

    private static string Render(IReadOnlyList<DescriptionPart> parts) =>
        string.Concat(parts.Select(p => p.Kind switch
        {
            DescriptionPartKind.Link => $"[{p.Text}]",
            DescriptionPartKind.Divider => "|---|",
            _ => p.Text,
        }));

    [Fact]
    public void Links_show_their_domain_and_keep_the_full_address()
    {
        var parts = DescriptionText.Parse(Invitation);
        var links = parts.Where(p => p.Kind == DescriptionPartKind.Link).ToList();

        Assert.Equal(["teams.microsoft.com", "aka.ms", "teams.microsoft.com"], links.Select(l => l.Text));
        Assert.Equal("https://teams.microsoft.com/meet/123456789?p=AbCdEfGh", links[0].Url);
        Assert.Equal("https://aka.ms/JoinTeamsMeeting?omkt=en-US", links[1].Url);
        Assert.StartsWith("https://teams.microsoft.com/l/meetup-join/", links[2].Url);
        Assert.EndsWith("%7d", links[2].Url);
    }

    [Fact]
    public void Outlook_angle_brackets_are_dropped_and_lines_of_underscores_become_dividers()
    {
        var text = Render(DescriptionText.Parse(Invitation));

        Assert.Equal(
            "Microsoft Teams meeting\nJoin: [teams.microsoft.com]\nMeeting ID: 123 456 789|---|" +
            "Need help? [aka.ms] | System reference [teams.microsoft.com]",
            text);
    }

    [Theory]
    [InlineData("See https://example.com/a.", "See [example.com].")]
    [InlineData("(https://example.com/a)", "([example.com])")]
    [InlineData("Go to https://www.example.org, then", "Go to [example.org], then")]
    [InlineData("Two: http://a.example/x https://b.example/y", "Two: [a.example] [b.example]")]
    public void Trailing_punctuation_stays_text(string description, string expected) =>
        Assert.Equal(expected, Render(DescriptionText.Parse(description)));

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("<ftp://example.com/x>")]
    [InlineData("mailto:someone@example.com")]
    public void Only_http_and_https_become_links(string description)
    {
        var parts = DescriptionText.Parse(description);
        Assert.All(parts, p => Assert.Equal(DescriptionPartKind.Text, p.Kind));
        Assert.Equal(description, Render(parts));
    }

    [Theory]
    [InlineData("-----")]
    [InlineData("=====")]
    [InlineData("_ _ _ _ _")]
    public void Divider_lines_between_text(string line)
    {
        var parts = DescriptionText.Parse($"Above\n{line}\nBelow");
        Assert.Equal("Above|---|Below", Render(parts));
    }

    [Fact]
    public void Short_dashes_and_text_with_dashes_are_text()
    {
        Assert.Equal("a\n----\nb", Render(DescriptionText.Parse("a\n----\nb")));
        Assert.Equal("Room - 2", Render(DescriptionText.Parse("Room - 2")));
    }

    [Fact]
    public void Leading_and_trailing_dividers_and_blank_lines_are_dropped()
    {
        Assert.Equal("Text", Render(DescriptionText.Parse("\n_____\n\nText\n\n_____\n")));
        Assert.Empty(DescriptionText.Parse("   \n "));
        Assert.Empty(DescriptionText.Parse(null));
    }

    [Fact]
    public void Plain_text_keeps_its_line_breaks()
    {
        Assert.Equal("Line one\n\nLine three", Render(DescriptionText.Parse("Line one\r\n\r\nLine three")));
    }
}

using System.Text.RegularExpressions;
using OnCue.UI.Components.Icons;
using OnCue.UI.Services;

namespace OnCue.Web.Tests;

/// <summary>The icon list, the embedded sprite and the emoji → mark map must not drift apart.</summary>
public sealed class IconTests
{
    private static string Sprite()
    {
        using var stream = typeof(IconData).Assembly.GetManifestResourceStream("oncue-icons.svg")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void Listed_icons_are_exactly_the_sprites_symbols()
    {
        var symbols = Regex.Matches(Sprite(), "<symbol id=\"oc-([a-z0-9-]+)\"").Select(m => m.Groups[1].Value);
        Assert.Equal(IconData.Sprite.Order(StringComparer.Ordinal), symbols.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("☀️", "mark-sun")] // with the variation selector
    [InlineData("☀", "mark-sun")]       // and without
    [InlineData("✍️", "mark-write")]
    [InlineData("📚", "mark-books")]
    [InlineData(" 📚 ", "mark-books")]
    [InlineData("🦄", null)] // unknown: drawn as text
    [InlineData("A", null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void Emoji_map_to_marks(string? emoji, string? mark) => Assert.Equal(mark, MarkIcons.For(emoji));

    [Fact]
    public void Every_offered_emoji_has_a_mark_in_the_sprite() =>
        Assert.All(PlanFormat.ProjectEmoji.Concat(PlanFormat.RoutineEmoji), e => Assert.Contains(MarkIcons.For(e)!, IconData.Sprite));
}

using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OnCue.Core.Localization;

namespace OnCue.Core.Tests.Localization;

public class LanguageChoiceTests
{
    private static CultureInfo C(string name) => CultureInfo.GetCultureInfo(name);

    [Theory]
    [InlineData("en", LanguagePreference.English)]
    [InlineData("NL", LanguagePreference.Dutch)]
    [InlineData(null, LanguagePreference.System)]
    [InlineData("de", LanguagePreference.System)]
    public void Parse_reads_the_stored_code(string? code, LanguagePreference expected) =>
        Assert.Equal(expected, LanguageChoice.Parse(code));

    [Fact]
    public void Code_round_trips()
    {
        foreach (var preference in Enum.GetValues<LanguagePreference>())
        {
            Assert.Equal(preference, LanguageChoice.Parse(LanguageChoice.Code(preference)));
        }
    }

    [Theory]
    [InlineData("nl-NL", "nl-NL")] // Dutch phone: Dutch
    [InlineData("nl-BE", "nl-BE")] // Flemish formats stay
    [InlineData("en-US", "en-US")]
    [InlineData("de-DE", "en-DE")] // no German: English text, German dates and times
    public void Automatic_follows_the_device_when_OnCue_has_its_language(string device, string expected) =>
        Assert.Equal(expected, LanguageChoice.Resolve(LanguagePreference.System, C(device)).Name);

    [Fact]
    public void English_on_a_Dutch_phone_keeps_the_Dutch_region()
    {
        var culture = LanguageChoice.Resolve(LanguagePreference.English, C("nl-NL"));
        Assert.Equal("en", culture.TwoLetterISOLanguageName);
        Assert.Equal("en-NL", culture.Name);
        Assert.Contains("H", culture.DateTimeFormat.ShortTimePattern); // 24-hour clock, as on the phone
    }

    [Fact]
    public void Dutch_on_a_phone_whose_region_has_no_Dutch_falls_back_to_the_Netherlands() =>
        Assert.Equal("nl-NL", LanguageChoice.Resolve(LanguagePreference.Dutch, C("ja-JP")).Name);

    [Fact]
    public void A_neutral_device_culture_still_gets_a_region() =>
        Assert.Equal("nl-NL", LanguageChoice.Resolve(LanguagePreference.System, C("nl")).Name);

    [Theory]
    [InlineData("nl-NL", "nl-NL")]
    [InlineData("en_GB", "en-GB")]
    [InlineData("nl", "nl")]
    [InlineData("xx-YY", null)]
    [InlineData("", null)]
    public void FromTag_parses_platform_language_tags(string tag, string? expected) =>
        Assert.Equal(expected, LanguageChoice.FromTag(tag)?.Name);
}

/// <summary>Strings.nl.resx must translate every English string and keep its placeholders.</summary>
public class DutchStringsTests
{
    private static readonly Regex Placeholder = new(@"\{\d+(?:[:,][^}]*)?\}", RegexOptions.Compiled);

    private static Dictionary<string, string> Load(string file) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "resources", file)).Root!
            .Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    [Fact]
    public void Every_string_has_a_Dutch_translation()
    {
        var english = Load("Strings.resx");
        var dutch = Load("Strings.nl.resx");

        Assert.Empty(english.Keys.Except(dutch.Keys));
        Assert.Empty(dutch.Keys.Except(english.Keys));
        Assert.Empty(dutch.Where(p => string.IsNullOrWhiteSpace(p.Value) && english[p.Key].Length > 0).Select(p => p.Key));
    }

    [Fact]
    public void Placeholders_match_the_English()
    {
        var english = Load("Strings.resx");
        var dutch = Load("Strings.nl.resx");

        var mismatches = english
            .Where(p => dutch.ContainsKey(p.Key))
            .Where(p => !Placeholders(p.Value).SequenceEqual(Placeholders(dutch[p.Key])))
            .Select(p => p.Key);
        Assert.Empty(mismatches);
    }

    private static IEnumerable<string> Placeholders(string text) =>
        Placeholder.Matches(text).Select(m => m.Value).Order(StringComparer.Ordinal);
}

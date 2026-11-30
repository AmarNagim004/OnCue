using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Parsing;

namespace OnCue.Core.Tests.Calendars;

public class HrLocationParserTests
{
    private static LocationInfo Parse(string? s) => HrLocationParser.Instance.Parse(s);

    [Fact]
    public void Single_room()
    {
        var info = Parse("H.3.312");
        Assert.Equal(LocationKind.Rooms, info.Kind);
        var room = Assert.Single(info.Rooms);
        Assert.Equal(("H.3.312", "H", 3, "312"), (room.Code, room.Building, room.Floor, room.Number));
        Assert.Null(room.Address);
        Assert.Null(room.Variant);
    }

    [Theory]
    [InlineData("WD.04.002 (Wijnhaven 103)", "WD.04.002", "WD", 4, "002", "Wijnhaven 103")]
    [InlineData("WN.05.025 (Wijnhaven 99)", "WN.05.025", "WN", 5, "025", "Wijnhaven 99")]
    [InlineData("LZ.04.320", "LZ.04.320", "LZ", 4, "320", null)]
    [InlineData("H.0.110", "H.0.110", "H", 0, "110", null)]
    public void Room_with_building_floor_and_address(string input, string code, string building, int floor, string number, string? address)
    {
        var room = Assert.Single(Parse(input).Rooms);
        Assert.Equal(code, room.Code);
        Assert.Equal(building, room.Building);
        Assert.Equal(floor, room.Floor);
        Assert.Equal(number, room.Number);
        Assert.Equal(address, room.Address);
    }

    [Fact]
    public void Variant_suffix_is_shown_but_ignored_for_the_floor()
    {
        var room = Assert.Single(Parse("H.5.314-T60").Rooms);
        Assert.Equal("H.5.314-T60", room.Code);
        Assert.Equal("T60", room.Variant);
        Assert.Equal(5, room.Floor);
        Assert.Equal("314", room.Number);
    }

    [Theory]
    [InlineData("H.1.114,WD.04.002 (Wijnhaven 103)")]
    [InlineData("H.1.114\\,WD.04.002 (Wijnhaven 103)")]   // escaped comma left in by some producers
    [InlineData("H.1.114, WD.04.002 (Wijnhaven 103)")]
    public void Comma_separated_rooms_each_get_their_floor(string input)
    {
        var info = Parse(input);
        Assert.Equal(LocationKind.Rooms, info.Kind);
        Assert.Collection(info.Rooms,
            r => Assert.Equal(("H.1.114", 1, (string?)null), (r.Code, r.Floor, r.Address)),
            r => Assert.Equal(("WD.04.002", 4, "Wijnhaven 103"), (r.Code, r.Floor, r.Address)));
    }

    [Fact]
    public void Address_with_comma_inside_parentheses_is_not_split()
    {
        var room = Assert.Single(Parse("WD.04.002 (Wijnhaven 103, Rotterdam)").Rooms);
        Assert.Equal("Wijnhaven 103, Rotterdam", room.Address);
    }

    [Theory]
    [InlineData("H.5.314-T60,H.5.314-C120", 2)]
    [InlineData("LZ.04.320,LZ.04.330", 2)]
    [InlineData("WD.04.002 (Wijnhaven 103),H.1.112", 2)]
    [InlineData("WN.05.025 (Wijnhaven 99),H.3.109", 2)]
    public void Multiple_room_lists(string input, int count)
    {
        Assert.Equal(count, Parse(input).Rooms.Count);
    }

    [Theory]
    [InlineData("ONLINE")]
    [InlineData("online")]
    public void Online(string input) => Assert.Equal(LocationKind.Online, Parse(input).Kind);

    [Theory]
    [InlineData("n.v.t.")]
    [InlineData("N.V.T.")]
    [InlineData("n.v.t")]
    [InlineData("nvt")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Not_applicable_or_empty_means_no_location(string? input) => Assert.Equal(LocationKind.None, Parse(input).Kind);

    [Theory]
    [InlineData("Somewhere else entirely")]
    [InlineData("Room 12")]
    [InlineData("H.3")]
    [InlineData("H..312")]
    [InlineData("12.3.4.5")]
    [InlineData("💥🎉")]
    [InlineData("((((")]
    [InlineData(",,,")]
    public void Garbage_is_kept_as_text_and_never_throws(string input)
    {
        var info = Parse(input);
        Assert.True(info.Kind is LocationKind.Text or LocationKind.None);
        if (info.Kind == LocationKind.Text)
        {
            Assert.Equal(input.Trim(), info.Raw);
        }
    }

    [Fact]
    public void Mixed_rooms_and_text_keeps_the_rooms()
    {
        var info = Parse("H.3.312, Aula");
        Assert.Equal(LocationKind.Rooms, info.Kind);
        Assert.Single(info.Rooms);
        Assert.Equal("H.3.312, Aula", info.Raw);
    }

    [Fact]
    public void Very_long_input_is_handled()
    {
        var input = string.Join(",", Enumerable.Range(1, 500).Select(i => $"H.{i % 9}.{i:000}"));
        Assert.Equal(500, Parse(input).Rooms.Count);
    }
}

public class PresetDetectionTests
{
    [Fact]
    public void Hr_style_files_are_detected() =>
        Assert.Equal(SourcePreset.HogeschoolRotterdam, LocationParsers.DetectPreset(Fixtures.Read("hr-sample.ics")));

    [Fact]
    public void Other_files_are_not() =>
        Assert.Equal(SourcePreset.None, LocationParsers.DetectPreset(Fixtures.Read("rfc-edge-cases.ics")));
}

public class GenericLocationParserTests
{
    [Fact]
    public void Shows_raw_text()
    {
        var info = GenericLocationParser.Instance.Parse("H.3.312");
        Assert.Equal(LocationKind.Text, info.Kind);
        Assert.Equal("H.3.312", info.Raw);
    }

    [Theory]
    [InlineData("Online")]
    [InlineData("https://teams.microsoft.com/l/meetup-join/abc")]
    public void Recognises_online(string input) => Assert.Equal(LocationKind.Online, GenericLocationParser.Instance.Parse(input).Kind);

    [Fact]
    public void Empty_is_none() => Assert.Equal(LocationKind.None, GenericLocationParser.Instance.Parse(" ").Kind);
}

public class DescriptionParserTests
{
    [Fact]
    public void Hr_description_yields_course_code_and_teachers()
    {
        var info = DescriptionParser.Parse("Web Application Development (INFWAD02)\n\nJ. de Vries\n\nWD.04.002 (Wijnhaven 103)\n\n", SourcePreset.HogeschoolRotterdam);
        Assert.Equal("INFWAD02", info.CourseCode);
        Assert.Equal("Web Application Development", info.CourseName);
        Assert.Equal(["J. de Vries"], info.Teachers);
        Assert.Null(info.Remainder);
    }

    [Fact]
    public void Multiple_teachers_and_extra_text()
    {
        var info = DescriptionParser.Parse("Software construction (INFSCP02)\n\nA. Bakker\nM. Jansen\n\nH.3.306\n\nBring your laptop.", SourcePreset.HogeschoolRotterdam);
        Assert.Equal(["A. Bakker", "M. Jansen"], info.Teachers);
        Assert.Equal("Bring your laptop.", info.Remainder);
    }

    [Fact]
    public void Hyphenated_code()
    {
        Assert.Equal("CMI-KEU01", DescriptionParser.Parse("Keuzevakken (CMI-KEU01)\n\nRoosterbureau CMI\n\nn.v.t.", SourcePreset.HogeschoolRotterdam).CourseCode);
    }

    [Theory]
    [InlineData("Just some notes about the meeting")]
    [InlineData("Lunch (with Sam)")]
    [InlineData("(A1)")]
    public void Non_matching_text_is_kept_untouched(string text)
    {
        var info = DescriptionParser.Parse(text, SourcePreset.HogeschoolRotterdam);
        Assert.Null(info.CourseCode);
        Assert.Equal(text, info.Remainder);
    }

    [Fact]
    public void Generic_sources_get_the_code_but_no_teacher_guessing()
    {
        var info = DescriptionParser.Parse("Calculus (MATH101)\n\nDr. Smith", SourcePreset.None);
        Assert.Equal("MATH101", info.CourseCode);
        Assert.Empty(info.Teachers);
        Assert.Equal("Dr. Smith", info.Remainder);
    }
}

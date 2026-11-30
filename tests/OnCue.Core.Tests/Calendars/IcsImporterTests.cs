using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Import;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Calendars;

public class IcsImporterHrTests
{
    private static readonly Guid Source = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static ImportResult ImportHr(IdentityStrategy identity = IdentityStrategy.Composite) =>
        IcsImporter.Import(Read("hr-sample.ics"), new ImportOptions
        {
            SourceId = Source,
            Preset = SourcePreset.HogeschoolRotterdam,
            Identity = identity,
            WindowStart = Ams(2026, 10, 1),
            WindowEnd = Ams(2027, 3, 1),
        });

    [Fact]
    public void Imports_every_event_without_warnings()
    {
        var result = ImportHr();
        Assert.Equal(14, result.Events.Count);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Times_respect_the_amsterdam_zone()
    {
        var wad = ImportHr().Events.First(e => e.Title == "Web App. Development");
        Assert.Equal(Ams(2026, 11, 2, 9), wad.Start);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 8, 0, 0, TimeSpan.Zero), wad.Start.ToUniversalTime());
        Assert.Equal(TimeSpan.FromMinutes(100), wad.End - wad.Start);
        Assert.Equal("Europe/Amsterdam", wad.TimeZoneId);
    }

    [Fact]
    public void Tzid_with_value_date_is_an_all_day_event()
    {
        var holiday = ImportHr().Events.Single(e => e.Title.StartsWith("Kerstvakantie", StringComparison.Ordinal));
        Assert.True(holiday.IsAllDay);
        Assert.Equal(new DateOnly(2026, 12, 21), holiday.StartDate);
        Assert.Equal(new DateOnly(2027, 1, 1), holiday.EndDate);
        Assert.Equal(LocationKind.None, holiday.Location.Kind);
    }

    [Fact]
    public void Rooms_floors_and_course_codes_are_structured()
    {
        var events = ImportHr().Events;
        var multi = events.Single(e => e.Start == Ams(2026, 11, 2, 13, 30));
        Assert.Equal(["H.1.114", "WD.04.002"], multi.Location.Rooms.Select(r => r.Code));
        Assert.Equal([1, 4], multi.Location.Rooms.Select(r => r.Floor ?? -1));
        Assert.Equal("Wijnhaven 103", multi.Location.Rooms[1].Address);
        Assert.Equal("INFSKL01S3", multi.CourseCode);
        Assert.Equal(["M. Jansen"], multi.Teachers);

        Assert.Equal(LocationKind.Online, events.Single(e => e.Start == Ams(2026, 11, 4, 9, 30)).Location.Kind);
        Assert.Equal(LocationKind.None, events.Single(e => e.Title == "Keuzevakken").Location.Kind);
        Assert.Equal(0, events.Single(e => e.Start == Ams(2026, 11, 5, 10)).Location.Rooms[0].Floor);
        Assert.Equal(LocationKind.Text, events.Single(e => e.Title == "Excursion").Location.Kind);
    }

    [Fact]
    public void Folded_description_is_unfolded()
    {
        var e = ImportHr().Events.Single(e => e.Start == Ams(2026, 11, 5, 12));
        Assert.Equal(["A. Bakker", "M. Jansen"], e.Teachers);
        Assert.Contains("Bring your laptop and charger.", e.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Composite_keys_ignore_uids()
    {
        var original = ImportHr().Events.Select(e => e.Key).ToHashSet();
        var regenerated = Read("hr-sample.ics").Replace("8000-0000000000", "9999-1234567890", StringComparison.Ordinal);
        var again = IcsImporter.Import(regenerated, new ImportOptions
        {
            SourceId = Source,
            Preset = SourcePreset.HogeschoolRotterdam,
            Identity = IdentityStrategy.Composite,
            WindowStart = Ams(2026, 10, 1),
            WindowEnd = Ams(2027, 3, 1),
        });
        Assert.Equal(original, again.Events.Select(e => e.Key).ToHashSet());
        Assert.All(again.Events, e => Assert.StartsWith("c:", e.Key, StringComparison.Ordinal));
    }

    [Fact]
    public void Events_outside_the_window_are_left_out()
    {
        var result = IcsImporter.Import(Read("hr-sample.ics"), new ImportOptions
        {
            SourceId = Source,
            Preset = SourcePreset.HogeschoolRotterdam,
            WindowStart = Ams(2026, 11, 4),
            WindowEnd = Ams(2026, 11, 5),
        });
        Assert.All(result.Events, e => Assert.Equal(new DateOnly(2026, 11, 4), e.LocalStartDate(Amsterdam)));
    }
}

public class IcsImporterEdgeCaseTests
{
    private static readonly Guid Source = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static ImportResult Import(DateTimeOffset? from = null, DateTimeOffset? to = null) =>
        IcsImporter.Import(Read("rfc-edge-cases.ics"), new ImportOptions
        {
            SourceId = Source,
            WindowStart = from ?? Ams(2026, 11, 1),
            WindowEnd = to ?? Ams(2027, 12, 31),
            FloatingZone = Amsterdam,
        });

    [Fact]
    public void Recurrence_with_exdate_and_override_across_march_dst()
    {
        var standups = Import().Events.Where(e => e.SeriesKey == "u:standup@example.test").OrderBy(e => e.Start).ToList();

        // COUNT=6 from 15 March, minus the EXDATE on 22 March = 5 occurrences.
        Assert.Equal(5, standups.Count);
        Assert.DoesNotContain(standups, e => e.LocalStartDate(Amsterdam) == new DateOnly(2027, 3, 22));

        // Always 09:00 local: 08:00 UTC before the DST change (28 March 2027), 07:00 UTC after.
        var march15 = standups.Single(e => e.LocalStartDate(Amsterdam) == new DateOnly(2027, 3, 15));
        var march29 = standups.Single(e => e.LocalStartDate(Amsterdam) == new DateOnly(2027, 3, 29));
        Assert.Equal(8, march15.Start.UtcDateTime.Hour);
        Assert.Equal(7, march29.Start.UtcDateTime.Hour);

        // The RECURRENCE-ID override moved 5 April to 10:30 but keeps the original identity.
        var moved = standups.Single(e => e.LocalStartDate(Amsterdam) == new DateOnly(2027, 4, 5));
        Assert.Equal("Team standup (moved)", moved.Title);
        Assert.Equal(Ams(2027, 4, 5, 10, 30), moved.Start);
        Assert.Equal(EventKeys.UidOccurrence("standup@example.test", Ams(2027, 4, 5, 9)), moved.Key);
        Assert.All(standups, e => Assert.True(e.IsRecurring));
    }

    [Fact]
    public void Event_spanning_the_october_dst_change_lasts_five_real_hours()
    {
        var shift = Import().Events.Single(e => e.Key == "u:night-shift@example.test");
        Assert.Equal(TimeSpan.FromHours(5), shift.End - shift.Start);
    }

    [Fact]
    public void Escaped_commas_are_unescaped()
    {
        var lunch = Import().Events.Single(e => e.Key == "u:lunch@example.test");
        Assert.Equal("Lunch, coffee & talk", lunch.Title);
        Assert.Equal("Cafe, 2nd floor", lunch.Location.Raw);
    }

    [Fact]
    public void Cancelled_events_are_kept_and_flagged()
    {
        Assert.Equal(EventStatus.Cancelled, Import().Events.Single(e => e.Key == "u:cancelled@example.test").Status);
    }

    [Fact]
    public void Floating_time_uses_the_given_zone()
    {
        Assert.Equal(Ams(2026, 12, 3, 8), Import().Events.Single(e => e.Key == "u:floating@example.test").Start);
    }

    [Fact]
    public void Broken_event_is_skipped_with_a_warning_and_the_rest_imports()
    {
        var result = Import();
        Assert.DoesNotContain(result.Events, e => e.Title == "Broken start");
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(EventKeys.Hash("broken@example.test"), warning.UidHash);
        Assert.DoesNotContain("broken", warning.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Multi_day_all_day_event()
    {
        var trip = Import().Events.Single(e => e.Key == "u:trip@example.test");
        Assert.True(trip.IsAllDay);
        Assert.Equal((new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 10)), (trip.StartDate!.Value, trip.EndDate!.Value));
    }

    [Fact]
    public void Duplicate_uids_keep_both_events()
    {
        var dups = Import().Events.Where(e => e.Key.StartsWith("u:dup@example.test", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, dups.Count);
        Assert.Equal(2, dups.Select(e => e.Key).Distinct().Count());
    }

    [Fact]
    public void Folded_summary_and_duration()
    {
        var e = Import().Events.Single(e => e.Key == "u:folded@example.test");
        Assert.Equal("A very long summary line that is folded according to RFC 5545 so that it continues on the next line", e.Title);
        Assert.Equal(TimeSpan.FromMinutes(45), e.End - e.Start);
    }

    [Fact]
    public void Calendar_name_is_read()
    {
        Assert.Equal("Edge cases", Import().CalendarName);
    }

    [Fact]
    public void Past_events_outside_the_window_are_dropped()
    {
        Assert.DoesNotContain(Import().Events, e => e.Key == "u:past@example.test");
    }

    [Fact]
    public void Lf_only_line_endings_and_bom_are_accepted()
    {
        var text = "﻿" + Read("rfc-edge-cases.ics").Replace("\r\n", "\n", StringComparison.Ordinal);
        var result = IcsImporter.Import(text, new ImportOptions { SourceId = Source, WindowStart = Ams(2026, 11, 1), WindowEnd = Ams(2027, 12, 31) });
        Assert.Contains(result.Events, e => e.Key == "u:lunch@example.test");
    }

    [Fact]
    public void Structurally_broken_file_falls_back_to_per_event_parsing()
    {
        // An unterminated VALARM inside one event breaks the file; the other events still import.
        var text = Read("rfc-edge-cases.ics").Replace(
            "UID:cancelled@example.test\r\n",
            "UID:cancelled@example.test\r\nBEGIN:VALARM\r\nTRIGGER:garbage\r\n",
            StringComparison.Ordinal);
        var result = IcsImporter.Import(text, new ImportOptions { SourceId = Source, WindowStart = Ams(2026, 11, 1), WindowEnd = Ams(2027, 12, 31) });
        Assert.Contains(result.Events, e => e.Key == "u:lunch@example.test");
        Assert.Contains(result.Events, e => e.Key == "u:trip@example.test");
        // The series and its RECURRENCE-ID override are parsed together, so 5 April isn't duplicated.
        Assert.Equal(5, result.Events.Count(e => e.SeriesKey == "u:standup@example.test"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello world")]
    [InlineData("<html><body>Sign in</body></html>")]
    public void Non_calendar_input_throws_a_format_error(string text)
    {
        Assert.Throws<CalendarFormatException>(() =>
            IcsImporter.Import(text, new ImportOptions { SourceId = Source, WindowStart = Ams(2026, 1, 1), WindowEnd = Ams(2027, 1, 1) }));
    }
}

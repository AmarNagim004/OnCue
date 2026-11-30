using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Import;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Calendars;

public class VCalendarConverterTests
{
    private const string Vcs = """
        BEGIN:VCALENDAR
        VERSION:1.0
        PRODID:-//Old Phone//EN
        BEGIN:VEVENT
        UID:vcs-1
        SUMMARY;ENCODING=QUOTED-PRINTABLE;CHARSET=UTF-8:Caf=C3=A9 meeting
        DESCRIPTION;ENCODING=QUOTED-PRINTABLE:Line one=0D=0ALine two, with comma
        DTSTART:20261207T090000Z
        DTEND:20261207T100000Z
        RRULE:W1 MO WE #4
        AALARM:20261207T085000Z
        END:VEVENT
        END:VCALENDAR
        """;

    [Fact]
    public void Detects_vcalendar_1() => Assert.True(VCalendarConverter.LooksLikeVCalendar(Vcs));

    [Fact]
    public void Converts_and_imports()
    {
        var ics = VCalendarConverter.ToICalendar(Vcs);
        Assert.Contains("VERSION:2.0", ics, StringComparison.Ordinal);
        Assert.DoesNotContain("AALARM", ics, StringComparison.Ordinal);

        var result = IcsImporter.Import(ics, new ImportOptions { SourceId = Guid.NewGuid(), WindowStart = Ams(2026, 12, 1), WindowEnd = Ams(2027, 1, 1) });
        Assert.Equal(4, result.Events.Count);   // MO, WE, MO, WE
        Assert.All(result.Events, e => Assert.Equal("Café meeting", e.Title));
        Assert.Equal("Line one\r\nLine two, with comma".Replace("\r\n", "\n", StringComparison.Ordinal),
            result.Events[0].Description!.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("D1 #10", "FREQ=DAILY;COUNT=10")]
    [InlineData("D2 #0", "FREQ=DAILY;INTERVAL=2")]
    [InlineData("W1 MO WE FR #0", "FREQ=WEEKLY;BYDAY=MO,WE,FR")]
    [InlineData("W2 TU 20271231T000000Z", "FREQ=WEEKLY;BYDAY=TU;INTERVAL=2;UNTIL=20271231T000000Z")]
    [InlineData("MD1 15 #6", "FREQ=MONTHLY;BYMONTHDAY=15;COUNT=6")]
    [InlineData("MD1 1- #0", "FREQ=MONTHLY;BYMONTHDAY=-1")]
    [InlineData("MP1 1+ MO #0", "FREQ=MONTHLY;BYDAY=1MO")]
    [InlineData("MP1 1- FR #3", "FREQ=MONTHLY;BYDAY=-1FR;COUNT=3")]
    [InlineData("YM1 6 #0", "FREQ=YEARLY;BYMONTH=6")]
    public void Converts_v1_rules(string v1, string expected) => Assert.Equal(expected, VCalendarConverter.ConvertRule(v1));

    [Fact]
    public void Unknown_rule_is_dropped() => Assert.Null(VCalendarConverter.ConvertRule("XYZ"));
}

public class CsvImporterTests
{
    private static ImportOptions Options => new()
    {
        SourceId = Guid.NewGuid(),
        WindowStart = Ams(2026, 1, 1),
        WindowEnd = Ams(2028, 1, 1),
        FloatingZone = Amsterdam,
    };

    [Fact]
    public void Google_export()
    {
        const string csv = """
            Subject,Start Date,Start Time,End Date,End Time,All Day Event,Description,Location,Private
            Web App. Development,12/7/2026,9:00 AM,12/7/2026,10:40 AM,False,"Bring laptop, charger",WD.04.002,False
            Study day,12/18/2026,,12/18/2026,,True,,,False
            """;
        var table = CsvImporter.ReadTable(csv);
        var mapping = CsvImporter.DetectMapping(table.Headers);
        Assert.NotNull(mapping);

        var events = CsvImporter.Import(table, mapping, Options).Events;
        Assert.Equal(2, events.Count);
        var wad = events.Single(e => !e.IsAllDay);
        Assert.Equal(Ams(2026, 12, 7, 9), wad.Start);
        Assert.Equal(Ams(2026, 12, 7, 10, 40), wad.End);
        Assert.Equal("Bring laptop, charger", wad.Description);
        Assert.Equal("WD.04.002", wad.Location.Raw);

        var allDay = events.Single(e => e.IsAllDay);
        Assert.Equal((new DateOnly(2026, 12, 18), new DateOnly(2026, 12, 19)), (allDay.StartDate!.Value, allDay.EndDate!.Value));
    }

    [Fact]
    public void Dutch_outlook_export_with_semicolons_and_day_first_dates()
    {
        const string csv = "﻿\"Onderwerp\";\"Begindatum\";\"Begintijd\";\"Einddatum\";\"Eindtijd\";\"Gehele dag\";\"Beschrijving\";\"Locatie\"\r\n" +
                           "\"Werkcollege\";\"3-12-2026\";\"13:30:00\";\"3-12-2026\";\"15:10:00\";\"Onwaar\";\"\";\"H.3.312\"\r\n";
        var table = CsvImporter.ReadTable(csv);
        var mapping = CsvImporter.DetectMapping(table.Headers)!;
        Assert.Equal(DateOrder.DayFirst, mapping.DateOrder);
        var evt = Assert.Single(CsvImporter.Import(table, mapping, Options).Events);
        Assert.Equal(Ams(2026, 12, 3, 13, 30), evt.Start);
    }

    [Fact]
    public void Quoted_newlines_and_escaped_quotes()
    {
        const string csv = "Subject,Start Date,Start Time,Description\n\"Talk: \"\"Intro\"\"\",2026-12-01,10:00,\"Line 1\nLine 2\"\n";
        var table = CsvImporter.ReadTable(csv);
        var evt = Assert.Single(CsvImporter.Import(table, CsvImporter.DetectMapping(table.Headers)!, Options).Events);
        Assert.Equal("Talk: \"Intro\"", evt.Title);
        Assert.Equal("Line 1\nLine 2", evt.Description);
        Assert.Equal(TimeSpan.FromHours(1), evt.End - evt.Start);   // no end → 1 hour
    }

    [Fact]
    public void Unknown_headers_need_a_manual_mapping()
    {
        var table = CsvImporter.ReadTable("Wat,Wanneer,Hoe laat\nGym,2026-12-02,18:00\n");
        Assert.Null(CsvImporter.DetectMapping(table.Headers));

        var mapping = new CsvColumnMapping { Title = 0, StartDate = 1, StartTime = 2 };
        var evt = Assert.Single(CsvImporter.Import(table, mapping, Options).Events);
        Assert.Equal(Ams(2026, 12, 2, 18), evt.Start);
    }

    [Fact]
    public void Day_first_is_detected_from_the_data()
    {
        var table = CsvImporter.ReadTable("Subject,Start Date,Start Time\nA,25/12/2026,10:00\nB,01/02/2027,10:00\n");
        var events = CsvImporter.Import(table, CsvImporter.DetectMapping(table.Headers)!, Options).Events;
        Assert.Contains(events, e => e.Title == "B" && e.Start == Ams(2027, 2, 1, 10));
    }

    [Fact]
    public void Bad_rows_are_skipped_with_a_warning()
    {
        var table = CsvImporter.ReadTable("Subject,Start Date\nGood,2026-12-01\nBad,not a date\n");
        var result = CsvImporter.Import(table, CsvImporter.DetectMapping(table.Headers)!, Options);
        Assert.Single(result.Events);
        Assert.Single(result.Warnings);
    }
}

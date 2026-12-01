using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Manual;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Calendars;

public class WorkScheduleTests
{
    private sealed class Harness
    {
        // Monday 1 March 2027, 08:00 in Amsterdam (DST starts on 28 March).
        public FakeTimeProvider Clock { get; } = new(Ams(2027, 3, 1, 8));
        public InMemoryKeyValueStore Storage { get; } = new();
        public CalendarStore Store { get; }
        public WorkScheduleService Schedules { get; }

        public Harness()
        {
            Clock.SetLocalTimeZone(Amsterdam);
            Store = new CalendarStore(Storage, new InMemorySecureStore());
            Schedules = new WorkScheduleService(Store, Clock);
        }

        public IReadOnlyList<CalendarEvent> Events(Guid id) => Store.EventsForSource(id).OrderBy(e => e.Start).ToList();

        public IReadOnlyList<CalendarEvent> On(Guid id, DayOfWeek day) =>
            Events(id).Where(e => TimeZoneInfo.ConvertTime(e.Start, Amsterdam).DayOfWeek == day).ToList();
    }

    private static WorkShift Shift(DayOfWeek day, int startHour, int endHour, int startMinute = 0) =>
        new() { Day = day, Start = new TimeOnly(startHour, startMinute), End = new TimeOnly(endHour, 0) };

    private static WorkScheduleDraft Draft(params WorkShift[] shifts) => new()
    {
        Name = "Albert Heijn",
        Place = "Coolsingel 1, Rotterdam",
        Shifts = shifts,
    };

    private static string Local(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, Amsterdam).ToString("ddd d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task Shifts_repeat_every_week_from_the_day_the_schedule_was_made()
    {
        var h = new Harness();
        var source = await h.Schedules.SaveAsync(null, Draft(Shift(DayOfWeek.Monday, 9, 17), Shift(DayOfWeek.Wednesday, 12, 20, 30)));

        Assert.Equal(SourceKind.WorkSchedule, source.Kind);
        var events = h.Events(source.Id);
        Assert.Equal("Mon 1 Mar 09:00", Local(events[0].Start));
        Assert.Equal("Mon 1 Mar 17:00", Local(events[0].End));
        Assert.Equal("Wed 3 Mar 12:30", Local(events[1].Start));
        Assert.Equal("Mon 8 Mar 09:00", Local(events[2].Start));
        Assert.All(events, e =>
        {
            Assert.Equal("Albert Heijn", e.Title);
            Assert.Null(e.ManualId); // shifts open the schedule, not the event editor
            Assert.True(e.IsRecurring);
            Assert.Equal("Coolsingel 1, Rotterdam", e.Location.Raw);
        });

        // Wall-clock times hold across the DST change, and a whole year ahead is there.
        Assert.All(h.On(source.Id, DayOfWeek.Monday), e => Assert.Equal(9, TimeZoneInfo.ConvertTime(e.Start, Amsterdam).Hour));
        Assert.Contains(h.On(source.Id, DayOfWeek.Monday), e => Local(e.Start) == "Mon 29 Mar 09:00");
        Assert.True(events[^1].Start > Ams(2027, 12, 1));
        Assert.Equal(events.Count, h.Store.GetSource(source.Id)!.EventCount);
    }

    [Fact]
    public async Task A_night_shift_ends_the_next_morning()
    {
        var h = new Harness();
        var source = await h.Schedules.SaveAsync(null, Draft(Shift(DayOfWeek.Friday, 22, 6)));

        var first = h.Events(source.Id)[0];
        Assert.Equal("Fri 5 Mar 22:00", Local(first.Start));
        Assert.Equal("Sat 6 Mar 06:00", Local(first.End));
    }

    [Fact]
    public async Task Changing_the_hours_keeps_notes_and_removing_a_day_removes_its_shifts()
    {
        var h = new Harness();
        var draft = Draft(Shift(DayOfWeek.Monday, 9, 17), Shift(DayOfWeek.Wednesday, 12, 20));
        var source = await h.Schedules.SaveAsync(null, draft);
        var monday = h.On(source.Id, DayOfWeek.Monday)[1]; // 8 March
        await h.Store.SaveOverlayAsync(new EventOverlay
        {
            Id = monday.Id,
            SourceId = source.Id,
            Note = "Bring the keys",
            Title = monday.Title,
            LocalDate = new DateOnly(2027, 3, 8),
        });

        await h.Schedules.SaveAsync(source.Id, draft with { Shifts = [Shift(DayOfWeek.Monday, 10, 18)] });

        Assert.Empty(h.On(source.Id, DayOfWeek.Wednesday));
        var moved = h.On(source.Id, DayOfWeek.Monday)[1];
        Assert.Equal("Mon 8 Mar 10:00", Local(moved.Start));
        Assert.Equal("Bring the keys", h.Store.GetOverlay(moved.Id)?.Note);
        Assert.Equal(new DateOnly(2027, 3, 1), h.Store.GetSchedule(source.Id)!.StartsOn); // editing doesn't restart it
    }

    [Fact]
    public async Task A_day_off_removes_one_shift_and_can_be_undone()
    {
        var h = new Harness();
        var source = await h.Schedules.SaveAsync(null, Draft(Shift(DayOfWeek.Monday, 9, 17)));
        var count = h.Events(source.Id).Count;
        var shift = h.On(source.Id, DayOfWeek.Monday)[2];
        var date = h.Schedules.DateOf(shift);
        Assert.Equal(new DateOnly(2027, 3, 15), date);

        await h.Schedules.SetDayOffAsync(source.Id, date, off: true);
        Assert.Equal(count - 1, h.Events(source.Id).Count);
        Assert.DoesNotContain(h.Events(source.Id), e => Local(e.Start) == "Mon 15 Mar 09:00");

        await h.Schedules.SetDayOffAsync(source.Id, date, off: false);
        Assert.Equal(count, h.Events(source.Id).Count);
    }

    [Fact]
    public async Task May_wake_me_is_the_days_series_setting()
    {
        var h = new Harness();
        var draft = Draft(Shift(DayOfWeek.Monday, 9, 17), Shift(DayOfWeek.Saturday, 10, 16)) with { NoWakeDays = [DayOfWeek.Saturday, DayOfWeek.Sunday] };
        var source = await h.Schedules.SaveAsync(null, draft);

        Assert.True(h.Schedules.MayWake(source.Id, DayOfWeek.Monday));
        Assert.False(h.Schedules.MayWake(source.Id, DayOfWeek.Saturday));
        Assert.True(h.Store.GetSeriesOverlay(h.On(source.Id, DayOfWeek.Saturday)[0])?.ExcludeFromWakeUp);
        // A day without a shift stores nothing.
        Assert.Null(h.Store.GetSeriesOverlay(source.Id, WorkSchedule.SeriesKey(source.Id, DayOfWeek.Sunday)));

        await h.Schedules.SaveAsync(source.Id, draft with { NoWakeDays = [] });
        Assert.True(h.Schedules.MayWake(source.Id, DayOfWeek.Saturday));
        Assert.Null(h.Store.GetSeriesOverlay(source.Id, WorkSchedule.SeriesKey(source.Id, DayOfWeek.Saturday)));
    }

    [Fact]
    public async Task The_schedule_is_stored_renamed_exported_and_deleted_with_its_calendar()
    {
        var h = new Harness();
        var source = await h.Schedules.SaveAsync(null, Draft(Shift(DayOfWeek.Tuesday, 8, 16)));

        var reloaded = new CalendarStore(h.Storage, new InMemorySecureStore());
        await reloaded.EnsureLoadedAsync();
        var stored = reloaded.GetSchedule(source.Id)!;
        Assert.Equal(new TimeOnly(8, 0), stored.ShiftOn(DayOfWeek.Tuesday)!.Start);
        Assert.Equal("Europe/Amsterdam", stored.TimeZoneId);

        // The calendar name is the shifts' title.
        await h.Store.SaveSourceAsync(h.Store.GetSource(source.Id)! with { Name = "AH" });
        await h.Schedules.RegenerateAsync(source.Id);
        Assert.All(h.Events(source.Id), e => Assert.Equal("AH", e.Title));

        var ics = h.Schedules.Export(source.Id);
        Assert.Contains("RRULE:FREQ=WEEKLY;BYDAY=TU", ics);
        Assert.Contains("SUMMARY:AH", ics);

        await h.Store.DeleteSourceAsync(source.Id);
        Assert.Null(h.Store.GetSchedule(source.Id));
        Assert.Empty(h.Store.EventsForSource(source.Id));
        var afterDelete = new CalendarStore(h.Storage, new InMemorySecureStore());
        await afterDelete.EnsureLoadedAsync();
        Assert.Empty(afterDelete.Schedules);
    }
}

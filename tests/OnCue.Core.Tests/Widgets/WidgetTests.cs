using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars;
using OnCue.Core.Planner;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;
using OnCue.Core.WakeUp;
using OnCue.Core.Widgets;
using OnCue.Core.Tests.Reminders;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Widgets;

public class WidgetSnapshotBuilderTests
{
    private static readonly DateTimeOffset Now = Ams(2026, 12, 1, 8, 35); // Tuesday
    private static readonly MissionSettings NoMission = new() { Kind = MissionKind.None };

    private static WidgetEventInput E(CalendarEvent e, LocationInfo? location = null, string color = "blue", bool placeholder = false, bool alarm = false) =>
        new(e, location ?? e.Location, color, placeholder, alarm);

    private static WidgetInputs Inputs(DateTimeOffset? now = null) => new() { Now = now ?? Now, Zone = Amsterdam };

    private static long U(DateTimeOffset at) => at.ToUnixTimeSeconds();

    [Fact]
    public void Shows_the_current_event_then_the_next_with_their_rooms()
    {
        var room = R.Rooms(new Room { Code = "WD.04.002", Floor = 4 });
        var current = R.Timed("a", Ams(2026, 12, 1, 8, 30), 60, "Web App", room);
        var next = R.Timed("b", Ams(2026, 12, 1, 10), 90, "Databases", room);
        var online = R.Timed("c", Ams(2026, 12, 1, 13), 60, "Project", room);
        var s = WidgetSnapshotBuilder.Build(Inputs() with
        {
            Events = [E(next), E(current), E(online, LocationInfo.Online)],
        });

        Assert.Equal(["Web App", "Databases", "Project"], s.Events.Select(e => e.Title));
        Assert.Equal("WD.04.002 · Floor 4", s.Events[0].Where);
        Assert.Equal("08:30–09:30", s.Events[0].Time);
        Assert.Equal(("Online", true), (s.Events[2].Where, s.Events[2].Online)); // the online override (M24)

        var now = U(Now);
        Assert.Equal("Web App", WidgetView.UpNext(s, now)!.Title);
        Assert.Equal("Now · until 09:30", WidgetView.When(s, s.Events[0], now));
        Assert.Equal(["Databases", "Project"], WidgetView.LaterToday(s, now, s.Events[0], 2).Select(e => e.Title));

        // Ten minutes after the first ends, the snapshot (unchanged) shows the next one counting down.
        var later = U(Ams(2026, 12, 1, 9, 35));
        Assert.Equal("Databases", WidgetView.UpNext(s, later)!.Title);
        Assert.Equal("in 25 min", WidgetView.When(s, WidgetView.UpNext(s, later)!, later));
        Assert.Equal("in 1 h 25 min", WidgetView.When(s, s.Events[1], U(Ams(2026, 12, 1, 8, 35))));
    }

    [Fact]
    public void Redraws_at_boundaries_every_minute_in_the_last_hour_and_every_five_before()
    {
        var first = R.Timed("a", Ams(2026, 12, 1, 8, 30), 60, "Web App");
        var next = R.Timed("b", Ams(2026, 12, 1, 12), 60, "Databases");
        var s = WidgetSnapshotBuilder.Build(Inputs() with { Events = [E(first), E(next)] });

        // During an event: nothing changes until it ends.
        Assert.Equal(U(Ams(2026, 12, 1, 9, 30)), WidgetView.NextRefresh(s, U(Now)));

        // 2 h 22 min before the next one: "in 2 h 25 min" (5-minute steps), redrawn on the next 5-minute mark.
        var morning = U(Ams(2026, 12, 1, 9, 38));
        Assert.Equal("in 2 h 25 min", WidgetView.When(s, s.Events[1], morning));
        Assert.Equal(U(Ams(2026, 12, 1, 9, 40)), WidgetView.NextRefresh(s, morning));

        // In the last hour: every minute.
        var close = U(Ams(2026, 12, 1, 11, 20)) + 30;
        Assert.Equal("in 40 min", WidgetView.When(s, s.Events[1], close));
        Assert.Equal(U(Ams(2026, 12, 1, 11, 21)), WidgetView.NextRefresh(s, close));

        // After the last event: the next midnight.
        Assert.Equal(U(Ams(2026, 12, 2, 0, 0)), WidgetView.NextRefresh(s, U(Ams(2026, 12, 1, 13, 5))));
    }

    [Fact]
    public void Leaves_out_cancelled_placeholder_and_finished_events()
    {
        var s = WidgetSnapshotBuilder.Build(Inputs() with
        {
            Events =
            [
                E(R.Timed("done", Ams(2026, 12, 1, 7), 60, "Earlier")),
                E(R.Timed("x", Ams(2026, 12, 1, 10), status: EventStatus.Cancelled, title: "Cancelled")),
                E(R.Timed("hr", Ams(2026, 12, 1, 11), title: "Reserved"), placeholder: true),
                E(R.Timed("ok", Ams(2026, 12, 1, 12), title: "Lunch talk")),
                E(R.Timed("far", Ams(2026, 12, 4, 12), title: "Too far")),
            ],
        });
        Assert.Equal(["Lunch talk"], s.Events.Select(e => e.Title));
    }

    [Fact]
    public void All_day_events_come_first_on_their_day_and_never_count_as_up_next()
    {
        var s = WidgetSnapshotBuilder.Build(Inputs() with
        {
            Events = [E(R.Timed("t", Ams(2026, 12, 1, 10), title: "Class")), E(R.AllDay("d", new DateOnly(2026, 12, 1), "Open day"))],
        });
        Assert.Equal(["Open day", "Class"], s.Events.Select(e => e.Title));
        Assert.Equal(("All day", ""), (s.Events[0].Time, s.Events[0].StartTime));
        Assert.Equal("Class", WidgetView.UpNext(s, U(Now))!.Title);
        Assert.Equal(["Open day", "Class"], WidgetView.Agenda(s, U(Now), 8).Select(e => e.Title));
    }

    [Fact]
    public void After_the_last_event_of_the_day_it_is_nothing_more_today_then_tomorrows_first()
    {
        var now = Ams(2026, 12, 1, 18);
        var s = WidgetSnapshotBuilder.Build(Inputs(now) with
        {
            Events = [E(R.Timed("t", Ams(2026, 12, 2, 9), title: "Tomorrow's class"))],
        });
        var next = WidgetView.UpNext(s, U(now));
        Assert.Equal("Tomorrow's class", next!.Title);
        Assert.True(WidgetView.NothingMoreToday(s, U(now), next));
        Assert.Equal("Tomorrow", WidgetView.DayOf(s, next.Day));
        Assert.Equal(["Today", "Tomorrow", "Thursday"], s.Days.Select(d => d.Label));
    }

    [Fact]
    public void A_wake_up_alarm_names_your_first_event_your_own_alarm_its_label()
    {
        var wake = new Alarm
        {
            Id = Guid.NewGuid(), Time = new(8, 0), Date = new DateOnly(2026, 12, 2), Mission = NoMission,
            WakeUp = new WakeUpLink
            {
                RuleId = Guid.NewGuid(), Day = new DateOnly(2026, 12, 2), Index = 0, Count = 2, EventId = "e",
                EventTitle = "Web App", EventStart = Ams(2026, 12, 2, 9),
            },
        };
        var own = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Label = "Gym", Mission = NoMission };
        var s = WidgetSnapshotBuilder.Build(Inputs() with
        {
            Rings =
            [
                new WidgetRingInput(wake, Ams(2026, 12, 2, 8), "Web App at 09:00", [Ams(2026, 12, 2, 8, 5)]),
                new WidgetRingInput(own, Ams(2026, 12, 3, 7), "Gym", []),
            ],
            SkipDates = [new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 9)],
        });

        Assert.Equal(2, s.Alarms.Count);
        var first = s.Alarms[0];
        Assert.Equal(("08:00", "Tomorrow", "Your day starts with Web App at 09:00", true), (first.Time, first.Day, first.Title, first.WakeUp));
        Assert.Equal(["08:05"], first.Series);
        Assert.Equal(AppLink.AutomaticAlarms, first.Link);
        Assert.Equal(("Gym", "Thursday", AppLink.Alarms), (s.Alarms[1].Title, s.Alarms[1].Day, s.Alarms[1].Link));

        // Only a skipped day before the next ring.
        Assert.Equal(["Today skipped"], s.Skipped.Select(k => WidgetView.SkipText(s, k, U(Now))));

        // Drawn after midnight without a new snapshot: tomorrow's alarm is today's, Thursday's is tomorrow's.
        var wednesday = U(Ams(2026, 12, 2, 0, 30));
        Assert.Equal("Today", WidgetView.DayLabel(s, first.Date, first.Day, wednesday));
        Assert.Equal("Tomorrow", WidgetView.DayLabel(s, s.Alarms[1].Date, s.Alarms[1].Day, wednesday));
        Assert.Equal("Thursday", WidgetView.DayLabel(s, s.Alarms[1].Date, s.Alarms[1].Day, U(Now)));
    }

    [Fact]
    public void Alarms_in_the_past_are_left_out_and_at_most_five_are_kept()
    {
        var rings = Enumerable.Range(0, 8).Select(i => new WidgetRingInput(
            new Alarm { Id = Guid.NewGuid(), Time = new(7, i), Mission = NoMission }, Ams(2026, 12, 2, 7, i), "Alarm", [])).ToList();
        rings.Add(new WidgetRingInput(new Alarm { Id = Guid.NewGuid(), Time = new(6, 0) }, Ams(2026, 12, 1, 6), "Past", []));
        var s = WidgetSnapshotBuilder.Build(Inputs() with { Rings = rings });
        Assert.Equal(WidgetSnapshotBuilder.MaxAlarms, s.Alarms.Count);
        Assert.DoesNotContain(s.Alarms, a => a.Title == "Past");
        Assert.Equal("07:00", WidgetView.NextAlarm(s, U(Now))!.Time);
    }

    [Fact]
    public void Tasks_keep_their_order_with_limits_and_totals()
    {
        var today = Enumerable.Range(0, 15).Select(i => new WidgetTaskInput(new PlanTask { Title = $"Task {i}", Date = new DateOnly(2026, 12, 1) }, i == 0 ? "green" : null)).ToList();
        today[1] = today[1] with
        {
            Task = today[1].Task with { Reminder = new TaskReminder { Date = new DateOnly(2026, 12, 1), Time = new TimeOnly(14, 0) } },
        };
        var anytime = Enumerable.Range(0, 7).Select(i => new WidgetTaskInput(new PlanTask { Title = $"Some day {i}" }, null)).ToList();
        var s = WidgetSnapshotBuilder.Build(Inputs() with { Today = today, Anytime = anytime });

        Assert.Equal(WidgetSnapshotBuilder.MaxTodayTasks, s.Tasks.Today.Count);
        Assert.Equal(15, s.Tasks.TodayTotal);
        Assert.Equal("Task 0", s.Tasks.Today[0].Title);
        Assert.Equal("green", s.Tasks.Today[0].Color);
        Assert.Equal("14:00", s.Tasks.Today[1].Time);
        Assert.Equal((WidgetSnapshotBuilder.MaxAnytimeTasks, 7), (s.Tasks.Anytime.Count, s.Tasks.AnytimeTotal));
    }

    [Fact]
    public void Boundaries_cover_starts_ends_midnight_and_rings_also_over_a_dst_weekend()
    {
        // Saturday 27 March 2027, 22:00: the clocks go forward that night.
        var now = Ams(2027, 3, 27, 22);
        var s = WidgetSnapshotBuilder.Build(Inputs(now) with
        {
            Events = [E(R.Timed("late", Ams(2027, 3, 27, 23), 60, "Late")), E(R.Timed("sun", Ams(2027, 3, 28, 10), 60, "Brunch"))],
            Rings = [new WidgetRingInput(new Alarm { Id = Guid.NewGuid(), Time = new(9, 0) }, Ams(2027, 3, 28, 9), "Alarm", [])],
        });

        var expected = new[]
        {
            Ams(2027, 3, 27, 23), Ams(2027, 3, 28), Ams(2027, 3, 28, 9), Ams(2027, 3, 28, 10), Ams(2027, 3, 28, 11), Ams(2027, 3, 29),
        }.Select(U);
        Assert.Equal(expected, s.Boundaries);
        Assert.Equal(23 * 3600, s.Days[1].End - s.Days[1].Start); // Sunday is 23 hours long
        Assert.All(s.Boundaries, b => Assert.True(b > U(now)));
    }

    [Fact]
    public void Empty_store_and_no_calendars()
    {
        var s = WidgetSnapshotBuilder.Build(Inputs() with { HasCalendars = false });
        Assert.Equal(WidgetState.NoCalendars, s.State);
        Assert.Empty(s.Events);
        Assert.Empty(s.Alarms);
        Assert.Null(WidgetView.UpNext(s, U(Now)));
        Assert.Equal(WidgetState.Ready, WidgetSnapshotBuilder.Build(Inputs()).State);
        Assert.Equal(WidgetState.Loading, new WidgetSnapshot().State); // what the widgets have before the first snapshot
    }

    [Fact]
    public void Dutch_texts_and_times_follow_the_culture()
    {
        var nl = CultureInfo.GetCultureInfo("nl-NL");
        var s = WidgetSnapshotBuilder.Build(Inputs(Ams(2026, 12, 1, 18)) with
        {
            Culture = nl,
            Texts = new WidgetStrings { Today = "Vandaag", Tomorrow = "Morgen" },
            Events = [E(R.Timed("t", Ams(2026, 12, 3, 9), title: "Les"))],
        });
        Assert.Equal(["Vandaag", "Morgen", "Donderdag"], s.Days.Select(d => d.Label));
        Assert.Equal("nl-NL", s.Culture);
        Assert.True(s.Clock24h);
        Assert.Equal("09:00–10:30", s.Events[0].Time);
    }

    [Fact]
    public void Changed_names_only_the_widgets_whose_part_changed()
    {
        var a = WidgetSnapshotBuilder.Build(Inputs() with { Events = [E(R.Timed("t", Ams(2026, 12, 1, 10)))] });
        Assert.Equal(WidgetKinds.All, WidgetSnapshotBuilder.Changed(null, a));
        Assert.Equal(WidgetKinds.None, WidgetSnapshotBuilder.Changed(a, a with { WrittenAt = a.WrittenAt + 60 }));

        var moved = WidgetSnapshotBuilder.Build(Inputs() with { Events = [E(R.Timed("t", Ams(2026, 12, 1, 11)))] });
        Assert.Equal(WidgetKinds.UpNext, WidgetSnapshotBuilder.Changed(a, moved));

        var task = a with { Tasks = new WidgetTasks { TodayTotal = 1, Today = [new WidgetTask("x", "Read", null, null, false)] } };
        Assert.Equal(WidgetKinds.Tasks | WidgetKinds.UpNext, WidgetSnapshotBuilder.Changed(a, task));

        var alarm = a with { Alarms = [new WidgetRing("a", 1, "07:00", "Today", "2026-12-01", "Alarm", false, [], AppLink.Alarms)] };
        Assert.Equal(WidgetKinds.Alarm, WidgetSnapshotBuilder.Changed(a, alarm));
        Assert.Equal(WidgetKinds.All, WidgetSnapshotBuilder.Changed(a, a with { Texts = new WidgetStrings { Today = "Vandaag" } }));
    }

    [Fact]
    public void A_snapshot_older_than_a_day_is_stale()
    {
        var s = WidgetSnapshotBuilder.Build(Inputs());
        Assert.False(WidgetView.IsStale(s, U(Now + TimeSpan.FromHours(23))));
        Assert.True(WidgetView.IsStale(s, U(Now + TimeSpan.FromHours(25))));
    }

    /// <summary>
    /// The JSON contract with the Swift widget extension: its previews decode this same file, so a renamed field
    /// breaks loudly. When the shape changes on purpose, this test rewrites the file: commit it with the change.
    /// </summary>
    [Fact]
    public void The_fixture_the_swift_widgets_decode_is_up_to_date()
    {
        var room = R.Rooms(new Room { Code = "WD.04.002", Floor = 4 });
        var wake = new Alarm
        {
            Id = Guid.Parse("33333333-3333-3333-3333-333333333333"), Time = new(8, 0), Date = new DateOnly(2026, 12, 2), Mission = NoMission,
            WakeUp = new WakeUpLink
            {
                RuleId = Guid.Parse("22222222-2222-2222-2222-222222222222"), Day = new DateOnly(2026, 12, 2), Index = 0, Count = 2, EventId = "e",
                EventTitle = "Web App. Development", EventStart = Ams(2026, 12, 2, 9),
            },
        };
        var snapshot = WidgetSnapshotBuilder.Build(Inputs() with
        {
            Culture = CultureInfo.GetCultureInfo("en-GB"),
            Events =
            [
                E(R.Timed("a", Ams(2026, 12, 1, 8, 30), 60, "Web App. Development", room), color: "coral", alarm: true),
                E(R.Timed("b", Ams(2026, 12, 1, 10), 90, "Databases", room), color: "sky"),
                E(R.Timed("c", Ams(2026, 12, 1, 13), 60, "Project meeting"), LocationInfo.Online, color: "green"),
                E(R.AllDay("d", new DateOnly(2026, 12, 2), "Open day"), color: "violet"),
            ],
            Rings = [new WidgetRingInput(wake, Ams(2026, 12, 2, 8), "Web App. Development at 09:00", [Ams(2026, 12, 2, 8, 10)])],
            SkipDates = [new DateOnly(2026, 12, 1)],
            Today =
            [
                new WidgetTaskInput(new PlanTask { Id = Guid.Parse("44444444-4444-4444-4444-444444444444"), Title = "Hand in report", Date = new DateOnly(2026, 12, 1) }, "coral"),
                new WidgetTaskInput(new PlanTask { Id = Guid.Parse("55555555-5555-5555-5555-555555555555"), Title = "Buy milk", Date = new DateOnly(2026, 12, 1) }, null),
            ],
            Anytime = [new WidgetTaskInput(new PlanTask { Id = Guid.Parse("66666666-6666-6666-6666-666666666666"), Title = "Read chapter 4" }, null)],
        });

        var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(CoreJson.Default.Options) { WriteIndented = true }).ReplaceLineEndings("\n") + "\n";
        var path = Path.Combine(RepoRoot(), "src", "OnCue.Widgets", "Fixtures", "snapshot.json");
        var existing = File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : null;
        if (existing != json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json);
        }

        // What the widgets draw at a few moments: build.sh checks the Swift port (WidgetLogic.swift) against these.
        var lines = new List<string> { "# now|upNext|when|nothingMoreToday|alarmTime|alarmDay|skip|nextRefresh" };
        foreach (var at in new[] { Ams(2026, 12, 1, 8, 35), Ams(2026, 12, 1, 9, 38), Ams(2026, 12, 1, 11, 33), Ams(2026, 12, 1, 12, 20) + TimeSpan.FromSeconds(30), Ams(2026, 12, 1, 14, 5), Ams(2026, 12, 2, 0, 30) })
        {
            var now = U(at);
            var next = WidgetView.UpNext(snapshot, now);
            var ring = WidgetView.NextAlarm(snapshot, now);
            var skip = snapshot.Skipped.FirstOrDefault(k => WidgetView.Today(snapshot, now) is not { } d || string.CompareOrdinal(k.Date, d.Date) >= 0);
            lines.Add(string.Join('|', now, next?.Title ?? "", next is null ? "" : WidgetView.When(snapshot, next, now),
                WidgetView.NothingMoreToday(snapshot, now, next) ? "1" : "0", ring?.Time ?? "",
                ring is null ? "" : WidgetView.DayLabel(snapshot, ring.Date, ring.Day, now),
                skip is null ? "" : WidgetView.SkipText(snapshot, skip, now), WidgetView.NextRefresh(snapshot, now)?.ToString(CultureInfo.InvariantCulture) ?? ""));
        }

        var expected = string.Join('\n', lines) + "\n";
        var expectedPath = Path.Combine(RepoRoot(), "src", "OnCue.Widgets", "Fixtures", "expected.txt");
        var existingExpected = File.Exists(expectedPath) ? File.ReadAllText(expectedPath).ReplaceLineEndings("\n") : null;
        if (existingExpected != expected)
        {
            File.WriteAllText(expectedPath, expected);
        }

        Assert.True(existing == json, "src/OnCue.Widgets/Fixtures/snapshot.json was out of date and has been rewritten: check it and commit it.");
        Assert.True(existingExpected == expected, "src/OnCue.Widgets/Fixtures/expected.txt was out of date and has been rewritten: check it and commit it.");
        Assert.Equal(snapshot, JsonSerializer.Deserialize(json, CoreJson.Default.WidgetSnapshot)! with
        {
            Days = snapshot.Days, Events = snapshot.Events, Alarms = snapshot.Alarms, Skipped = snapshot.Skipped, Tasks = snapshot.Tasks,
            Boundaries = snapshot.Boundaries,
        });
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".git")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found");
    }
}

public class AppLinkTests
{
    [Theory]
    [InlineData("oncue://open/today", AppLinkTarget.Today, null)]
    [InlineData("oncue://open/alarms", AppLinkTarget.Alarms, null)]
    [InlineData("oncue://open/alarms/automatic", AppLinkTarget.AutomaticAlarms, null)]
    [InlineData("oncue://open/plan/add", AppLinkTarget.QuickCapture, null)]
    [InlineData("oncue://open/task/0f8fad5bd9cb469fa16570867728950e", AppLinkTarget.Task, "0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("ONCUE://OPEN/today", AppLinkTarget.Today, null)]
    [InlineData("oncue://open/somewhere/else", AppLinkTarget.Today, null)]
    [InlineData("oncue://open/task/not-a-guid", AppLinkTarget.Today, null)]
    [InlineData("oncue://open/event/garbage", AppLinkTarget.Today, null)]
    [InlineData("oncue://open/", AppLinkTarget.Today, null)]
    public void Parses_only_its_own_routes(string text, AppLinkTarget target, string? id)
    {
        Assert.True(AppLink.TryParse(text, out var link));
        Assert.Equal(new AppLink(target, id), link);
    }

    [Theory]
    [InlineData("oncue://auth?code=abc")]
    [InlineData("https://open/today")]
    [InlineData("webcal://example.org/feed.ics")]
    [InlineData("not a link")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_links_are_not_ours(string? text) => Assert.False(AppLink.TryParse(text, out _));

    [Fact]
    public void Event_ids_round_trip_encoded()
    {
        var id = CalendarEvent.MakeId(Guid.NewGuid(), "uid-123@hr.nl/2026-12-01T09:00 #x?y");
        var url = AppLink.ForEvent(id);
        Assert.DoesNotContain("#", url);
        Assert.True(AppLink.TryParse(url, out var link));
        Assert.Equal(new AppLink(AppLinkTarget.Event, id), link);

        Assert.True(AppLink.TryParse(AppLink.ForTask(Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e")), out var task));
        Assert.Equal(AppLinkTarget.Task, task.Target);
        Assert.Equal("plan", task.Route);
    }
}

public class WidgetServiceTests
{
    private sealed class Host : IWidgetHost
    {
        public List<string> Writes { get; } = [];
        public List<WidgetKinds> Reloads { get; } = [];
        public List<WidgetAction> Queued { get; } = [];
        public bool Supported => true;
        public Exception? Fail { get; set; }

        public Task WriteAsync(string json)
        {
            if (Fail is { } fail)
            {
                throw fail;
            }

            lock (Writes)
            {
                Writes.Add(json);
            }

            return Task.CompletedTask;
        }

        public void Reload(WidgetKinds kinds) => Reloads.Add(kinds);

        public Task<IReadOnlyList<WidgetAction>> TakeActionsAsync()
        {
            var taken = Queued.ToList();
            Queued.Clear();
            return Task.FromResult<IReadOnlyList<WidgetAction>>(taken);
        }
    }

    private sealed class NoRings : IAlarmScheduler
    {
        public bool CanRing => true;
        public RingStyle Style => RingStyle.Single;
        public Task ArmAsync(IReadOnlyList<ScheduledRing> rings) => Task.CompletedTask;
        public Task<AlarmPermissions> GetPermissionsAsync() => Task.FromResult(new AlarmPermissions());
        public Task<bool> FixAsync(AlarmPermission permission) => Task.FromResult(false);
        public Task StartRingingAsync(RingingSound sound) => Task.CompletedTask;
        public Task StopRingingAsync() => Task.CompletedTask;
        public void Duck(TimeSpan duration) { }
        public Task PreviewAsync(string? soundKey) => Task.CompletedTask;
    }

    private sealed class NoNotifications : INotificationScheduler
    {
        public int Capacity => 64;
        public Task<NotificationAccess> GetAccessAsync() => Task.FromResult(NotificationAccess.Granted);
        public Task<NotificationAccess> RequestAccessAsync() => GetAccessAsync();
        public Task<bool> OpenSettingsAsync() => Task.FromResult(false);
        public Task<IReadOnlyCollection<int>> GetPendingIdsAsync() => Task.FromResult<IReadOnlyCollection<int>>([]);
        public Task ScheduleAsync(IReadOnlyList<PlannedNotification> items) => Task.CompletedTask;
        public Task CancelAsync(IReadOnlyCollection<int> ids) => Task.CompletedTask;
        public Task ClearDeliveredAsync(IReadOnlyCollection<int> ids) => Task.CompletedTask;
        public Task ShowNowAsync(PlannedNotification item) => Task.CompletedTask;
    }

    private sealed class Harness
    {
        public FakeTimeProvider Clock { get; } = new(Ams(2026, 12, 1, 8));
        public InMemoryKeyValueStore Storage { get; } = new();
        public CalendarStore Store { get; }
        public AlarmService Alarms { get; }
        public PlannerStore Planner { get; }
        public Host Host { get; } = new();
        public WidgetService Service { get; }

        public Harness()
        {
            Clock.SetLocalTimeZone(Amsterdam);
            Store = new CalendarStore(Storage, new InMemorySecureStore());
            var notifications = new NoNotifications();
            var reminders = new ReminderService(Store, notifications, Storage, Clock);
            Alarms = new AlarmService(Storage, new NoRings(), reminders, Clock);
            var wakeUp = new WakeUpService(Store, Alarms, notifications, Storage, Clock);
            Planner = new PlannerStore(Storage, Clock);
            Service = new WidgetService(Store, Alarms, wakeUp, Planner, Host, Clock);
        }

        public async Task LoadAsync()
        {
            await Store.EnsureLoadedAsync();
            await Planner.EnsureLoadedAsync();
            await Alarms.EnsureLoadedAsync();
        }

        public int Writes
        {
            get
            {
                lock (Host.Writes)
                {
                    return Host.Writes.Count;
                }
            }
        }

        /// <summary>Timer callbacks start the update on the thread pool: wait (briefly, in real time) for the write.</summary>
        public async Task WaitForWritesAsync(int count)
        {
            for (var i = 0; i < 200 && Writes < count; i++)
            {
                await Task.Delay(10);
            }
        }
    }

    [Fact]
    public async Task Changes_are_debounced_into_one_write()
    {
        var h = new Harness();
        await h.LoadAsync();
        h.Service.Start();
        await h.Planner.SaveTaskAsync(new PlanTask { Title = "One", Date = new DateOnly(2026, 12, 1) });
        await h.Planner.SaveTaskAsync(new PlanTask { Title = "Two", Date = new DateOnly(2026, 12, 1) });

        h.Clock.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(50);
        Assert.Equal(0, h.Writes);

        h.Clock.Advance(TimeSpan.FromSeconds(1.5));
        await h.WaitForWritesAsync(1);
        Assert.Equal(1, h.Writes);
        Assert.Equal(2, h.Service.Last!.Tasks.TodayTotal);
        Assert.Equal([WidgetKinds.All], h.Host.Reloads);
    }

    [Fact]
    public async Task Nothing_is_written_when_nothing_changed_and_only_changed_widgets_reload()
    {
        var h = new Harness();
        await h.LoadAsync();
        Assert.Equal(WidgetKinds.All, await h.Service.UpdateAsync());

        h.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(WidgetKinds.None, await h.Service.UpdateAsync());
        Assert.Equal(1, h.Writes);

        await h.Planner.SaveTaskAsync(new PlanTask { Title = "Read", Date = new DateOnly(2026, 12, 1) });
        Assert.Equal(WidgetKinds.Tasks | WidgetKinds.UpNext, await h.Service.UpdateAsync());

        await h.Alarms.SaveAsync(new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Mission = new MissionSettings { Kind = MissionKind.None } });
        Assert.Equal(WidgetKinds.Alarm, await h.Service.UpdateAsync());
        Assert.Equal(3, h.Writes);

        // Unchanged for 12 hours: rewritten (fresh WrittenAt, so it isn't stale), without reloading anything.
        h.Clock.Advance(WidgetService.RewriteAfter);
        await h.Service.UpdateAsync();
        Assert.Equal(4, h.Writes);
    }

    [Fact]
    public async Task Status_says_when_it_was_written_and_why_a_write_failed()
    {
        var h = new Harness();
        await h.LoadAsync();
        Assert.Equal(new WidgetStatus(true, null, null), h.Service.Status);

        h.Host.Fail = new IOException("widgets.json could not be written");
        await Assert.ThrowsAsync<IOException>(h.Service.UpdateAsync);
        Assert.Equal(new WidgetStatus(true, null, "widgets.json could not be written"), h.Service.Status);

        h.Host.Fail = null;
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(WidgetKinds.All, await h.Service.UpdateAsync());
        Assert.Equal(new WidgetStatus(true, h.Clock.GetUtcNow(), null), h.Service.Status);
    }

    [Fact]
    public async Task The_language_switch_and_midnight_rebuild()
    {
        var h = new Harness();
        await h.LoadAsync();
        h.Service.Start();
        h.Clock.Advance(WidgetService.Debounce);
        await h.WaitForWritesAsync(1);
        Assert.Equal("Today", h.Service.Last!.Days[0].Label);

        h.Service.Texts = new WidgetStrings { Today = "Vandaag" };
        h.Clock.Advance(WidgetService.Debounce);
        await h.WaitForWritesAsync(2);
        Assert.Equal("Vandaag", h.Service.Last!.Days[0].Label);

        // Just after midnight, today is the next day (no change needed to trigger it).
        h.Clock.SetUtcNow(Ams(2026, 12, 2) + TimeSpan.FromSeconds(2));
        await h.WaitForWritesAsync(3);
        Assert.Equal("2026-12-02", h.Service.Last!.Days[0].Date);
    }

    [Fact]
    public async Task Queued_ticks_skip_deleted_tasks_and_repeats_and_advance_a_repeating_task_once()
    {
        var h = new Harness();
        await h.LoadAsync();
        var plain = await h.Planner.SaveTaskAsync(new PlanTask { Title = "Plain", Date = new DateOnly(2026, 12, 1) });
        var repeating = await h.Planner.SaveTaskAsync(new PlanTask
        {
            Title = "Water plants", Date = new DateOnly(2026, 12, 1),
            Reminder = new TaskReminder
            {
                Date = new DateOnly(2026, 12, 1), Time = new TimeOnly(9, 0),
                Repeat = new ReminderRepeat { Frequency = ReminderFrequency.Daily, Interval = 1 },
            },
        });
        var gone = await h.Planner.SaveTaskAsync(new PlanTask { Title = "Gone", Date = new DateOnly(2026, 12, 1) });
        await h.Planner.DeleteTaskAsync(gone.Id);

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        var at = h.Clock.GetUtcNow().ToUnixTimeSeconds();
        h.Host.Queued.AddRange(
        [
            new WidgetAction(plain.Id, true, at),
            new WidgetAction(plain.Id, true, at), // the same tick twice
            new WidgetAction(repeating.Id, true, at),
            new WidgetAction(repeating.Id, true, at + 1),
            new WidgetAction(gone.Id, true, at),
        ]);
        await h.Service.RefreshNowAsync();

        Assert.True(h.Planner.GetTask(plain.Id)!.IsDone);
        Assert.True(h.Planner.GetTask(repeating.Id)!.IsDone);
        Assert.Single(h.Planner.Tasks, t => t.Title == "Water plants" && !t.IsDone); // one next task, not two
        Assert.Null(h.Planner.GetTask(gone.Id));
        Assert.Empty(h.Host.Queued);
        Assert.DoesNotContain(h.Service.Last!.Tasks.Today, t => t.Title == "Plain");
    }

    [Fact]
    public async Task A_tick_older_than_a_change_on_another_device_loses()
    {
        var h = new Harness();
        await h.LoadAsync();
        var tickedAt = h.Clock.GetUtcNow().ToUnixTimeSeconds();
        h.Clock.Advance(TimeSpan.FromMinutes(10));
        var task = await h.Planner.SaveTaskAsync(new PlanTask { Title = "Edited later", Date = new DateOnly(2026, 12, 1) });

        Assert.Equal(0, await h.Service.ApplyActionsAsync([new WidgetAction(task.Id, true, tickedAt)]));
        Assert.False(h.Planner.GetTask(task.Id)!.IsDone);
    }
}

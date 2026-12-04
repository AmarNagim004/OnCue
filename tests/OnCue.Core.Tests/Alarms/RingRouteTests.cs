using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Alarms;
using OnCue.Core.Storage;

namespace OnCue.Core.Tests.Alarms;

public class RingRouteTests
{
    private static readonly Guid AlarmA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid AlarmB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset Seven = new(2026, 12, 4, 6, 15, 0, TimeSpan.Zero);

    private static RingOutput Speaker => new(RingOutputKind.Speaker, "Speaker");

    private static RingOutput Ear => new(RingOutputKind.EarSpeaker, "Receiver");

    private static RingOutput AirPods => new(RingOutputKind.Bluetooth, "AirPods Pro");

    private static RingRouteEntry Entry(Guid alarm, DateTimeOffset ringAt, int seconds, bool own, params RingOutput[] outputs) =>
        new() { AlarmId = alarm, RingAt = ringAt, At = ringAt.AddSeconds(seconds), OwnSound = own, Outputs = [.. outputs] };

    [Fact]
    public void The_iPhone_ear_speaker_next_to_the_loudspeaker_is_just_the_speaker()
    {
        Assert.Equal([Speaker], RingRoute.Parts([Ear, Speaker]));
        Assert.True(RingRoute.IsSpeakerOnly([Speaker, Ear]));
    }

    [Fact]
    public void The_ear_speaker_alone_is_named_and_is_not_the_speaker()
    {
        Assert.Equal([Ear], RingRoute.Parts([Ear]));
        Assert.False(RingRoute.IsSpeakerOnly([Ear]));
        Assert.False(RingRoute.IncludesSpeaker([Ear]));
    }

    [Fact]
    public void Android_alarms_on_the_speaker_and_a_headset_list_both_speaker_first()
    {
        var parts = RingRoute.Parts([AirPods, Speaker]);
        Assert.Equal([Speaker, AirPods], parts);
        Assert.True(RingRoute.IncludesSpeaker(parts));
        Assert.False(RingRoute.IsSpeakerOnly(parts));
    }

    [Fact]
    public void Repeated_and_blank_names_collapse()
    {
        var parts = RingRoute.Parts([AirPods, AirPods with { Name = " AirPods Pro " }, new(RingOutputKind.Headphones, ""), new(RingOutputKind.Headphones, null)]);
        Assert.Equal([new RingOutput(RingOutputKind.Headphones), AirPods], parts);
    }

    [Fact]
    public void Nothing_playing_is_no_route()
    {
        Assert.Empty(RingRoute.Parts([]));
        Assert.False(RingRoute.IsSpeakerOnly([]));
    }

    [Fact]
    public void The_last_ring_lists_each_route_it_went_through_in_order()
    {
        var earlier = Seven.AddDays(-1);
        var log = new List<RingRouteEntry>
        {
            Entry(AlarmB, earlier, 0, true, Speaker),
            Entry(AlarmA, Seven, 0, true, AirPods),
            Entry(AlarmA, Seven, 1, true, Speaker, Ear),
            Entry(AlarmA, Seven, 2, true), // between routes: nothing playing
            Entry(AlarmA, Seven, 5, true, Speaker),
        };

        var last = RingRoute.Last(log)!;
        Assert.Equal(Seven, last.RingAt);
        Assert.True(last.OwnSound);
        Assert.Equal(2, last.Routes.Count);
        Assert.Equal([AirPods], last.Routes[0]);
        Assert.Equal([Speaker], last.Routes[1]);
    }

    [Fact]
    public void A_ring_OnCue_only_watched_is_the_system_alarm_only()
    {
        var last = RingRoute.Last([Entry(AlarmA, Seven, 0, false)])!;
        Assert.False(last.OwnSound);
        Assert.Empty(last.Routes);
        Assert.Null(RingRoute.Last([]));
    }

    [Fact]
    public void Appending_skips_a_repeat_and_keeps_the_newest()
    {
        var log = RingRoute.Append([], Entry(AlarmA, Seven, 0, true, Speaker));
        Assert.Same(log[0], RingRoute.Append(log, Entry(AlarmA, Seven, 1, true, Speaker, Ear))[0]);
        Assert.Single(RingRoute.Append(log, Entry(AlarmA, Seven, 1, true, Speaker, Ear)));
        Assert.Equal(2, RingRoute.Append(log, Entry(AlarmA, Seven, 1, true, AirPods)).Count);

        var many = new List<RingRouteEntry>();
        for (var i = 0; i < RingRoute.Keep + 5; i++)
        {
            many = RingRoute.Append(many, Entry(AlarmA, Seven.AddMinutes(i), 0, true, Speaker));
        }

        Assert.Equal(RingRoute.Keep, many.Count);
        Assert.Equal(Seven.AddMinutes(RingRoute.Keep + 4), many[^1].RingAt);
    }

    [Fact]
    public void An_interruption_and_an_opened_OnCue_are_kept_once_and_shown()
    {
        var log = RingRoute.Append([], Entry(AlarmA, Seven, 0, true, Speaker));
        var pause = Entry(AlarmA, Seven, 2, true) with { Note = RingRoute.InterruptedNote };
        log = RingRoute.Append(log, pause);
        Assert.Equal(2, log.Count);
        Assert.Equal(2, RingRoute.Append(log, pause with { At = Seven.AddSeconds(9) }).Count); // once per ring

        // The route after a marker is compared with the last route, not with the marker.
        Assert.Equal(2, RingRoute.Append(log, Entry(AlarmA, Seven, 3, true, Speaker)).Count);

        var last = RingRoute.Last(log)!;
        Assert.True(last.Interrupted);
        Assert.False(last.OpenedApp);
        Assert.Equal([[Speaker]], last.Routes.Select(r => r.ToArray()).ToArray());
        Assert.False(RingRoute.Last([Entry(AlarmA, Seven, 0, true, Speaker)])!.Interrupted);
    }

    [Fact]
    public async Task Stop_opening_OnCue_marks_the_newest_ring()
    {
        var clock = new FakeTimeProvider(Seven);
        var log = new RingRouteLogService(new InMemoryKeyValueStore(), clock);
        await log.MarkLastAsync(RingRoute.OpenedAppNote); // no ring yet: nothing to mark
        Assert.Empty(log.Entries);

        await log.RecordAsync(AlarmB, Seven.AddDays(-1), ownSound: true, [Speaker]);
        await log.RecordAsync(AlarmA, Seven, ownSound: false, [], "system alarm");
        clock.Advance(TimeSpan.FromSeconds(20));
        await log.MarkLastAsync(RingRoute.OpenedAppNote);

        var last = log.Last!;
        Assert.Equal(Seven, last.RingAt);
        Assert.True(last.OpenedApp);
        Assert.False(last.OwnSound);
    }

    [Fact]
    public async Task The_log_is_kept_on_the_device_and_survives_a_restart()
    {
        var store = new InMemoryKeyValueStore();
        var clock = new FakeTimeProvider(Seven);
        var log = new RingRouteLogService(store, clock);
        var changed = 0;
        log.Changed += () => changed++;

        await log.RecordAsync(AlarmA, Seven, ownSound: true, [AirPods], "start");
        clock.Advance(TimeSpan.FromSeconds(1));
        await log.RecordAsync(AlarmA, Seven, ownSound: true, [Speaker, Ear], "route");
        await log.RecordAsync(AlarmA, Seven, ownSound: true, [Speaker], "route"); // the same route again
        Assert.Equal(2, changed);

        var again = new RingRouteLogService(store, clock);
        await again.EnsureLoadedAsync();
        Assert.Equal(2, again.Entries.Count);
        Assert.Equal("start", again.Entries[0].Note);
        Assert.Equal([[AirPods], [Speaker]], again.Last!.Routes.Select(r => r.ToArray()).ToArray());
        Assert.DoesNotContain(RingRouteLogService.Collection, OnCue.Core.Accounts.SyncCollections.Documents);
    }
}

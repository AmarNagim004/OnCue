using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Abstractions;
using OnCue.Core.Accounts;
using OnCue.Core.Alarms;
using OnCue.Core.Storage;
using OnCue.Core.WakeUp;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Alarms;

/// <summary>M27: vibration patterns, like Alarmy's list.</summary>
public class VibrationPatternTests
{
    [Fact]
    public void Every_pattern_has_a_unique_key_and_sensible_beats()
    {
        Assert.Equal(VibrationPatterns.All.Count, VibrationPatterns.Keys.Distinct().Count());
        Assert.DoesNotContain(VibrationPatterns.Off, VibrationPatterns.Keys);
        Assert.Equal(VibrationPatterns.Default, VibrationPatterns.All[0].Key);
        Assert.All(VibrationPatterns.All, p =>
        {
            Assert.NotEmpty(p.Loop);
            Assert.InRange(p.LoopMs, 250, 6000); // a loop you can feel as a rhythm
            Assert.All(p.Steps, s => Assert.InRange(s.Strength, 0.1, 1));
            Assert.All(p.Steps, s => Assert.True(s.OnMs > 0 && s.OffMs >= 0));
        });
    }

    [Fact]
    public void Unknown_or_missing_keys_vibrate_like_before_and_basic_is_stored_as_null()
    {
        Assert.Same(VibrationPatterns.Basic, VibrationPatterns.Get(null));
        Assert.Same(VibrationPatterns.Basic, VibrationPatterns.Get("a-newer-pattern"));
        Assert.Same(VibrationPatterns.Sos, VibrationPatterns.Get("sos"));
        Assert.Equal(new[] { 800, 600 }, VibrationPatterns.Basic.WebSequence(1)); // the pre-M27 rhythm

        Assert.Null(VibrationPatterns.Effective(false, "sos"));
        Assert.Equal("sos", VibrationPatterns.Effective(true, "sos"));
        Assert.Equal("basic", VibrationPatterns.Effective(true, null));

        Assert.Null(VibrationPatterns.Stored("basic"));
        Assert.Null(VibrationPatterns.Stored(null));
        Assert.Equal("waltz", VibrationPatterns.Stored("waltz"));
    }

    [Fact]
    public void Android_waveform_plays_the_intro_once_then_loops()
    {
        var (timings, amplitudes, repeat) = VibrationPatterns.Rising.Waveform();

        Assert.Equal(1 + VibrationPatterns.Rising.Steps.Count * 2, timings.Length);
        Assert.Equal(timings.Length, amplitudes.Length);
        Assert.Equal((0L, 0), (timings[0], amplitudes[0]));
        Assert.Equal((100L, 51), (timings[1], amplitudes[1])); // 20 % strength
        Assert.Equal((3900L, 0), (timings[2], amplitudes[2]));
        Assert.Equal(1 + 6 * 2, repeat); // loops on its last beat, Basic
        Assert.Equal((800L, 255), (timings[repeat], amplitudes[repeat]));

        var (_, _, basicRepeat) = VibrationPatterns.Basic.Waveform();
        Assert.Equal(1, basicRepeat);
    }

    [Fact]
    public void A_preview_waveform_stops_after_the_time_given_on_a_whole_beat()
    {
        var (timings, amplitudes) = VibrationPatterns.Basic.Waveform(5000);

        Assert.Equal(0, timings[0]);
        Assert.Equal(1 + 4 * 2, timings.Length); // 4 beats of 1.4 s start before 5 s
        Assert.Equal(5600, timings.Sum());
        Assert.All(amplitudes.Where((_, i) => i % 2 == 0), a => Assert.Equal(0, a));
    }

    [Fact]
    public void Iphone_pulses_keep_the_rhythm_but_never_come_closer_than_its_buzz()
    {
        var basic = VibrationPatterns.Basic.Pulses(5000).ToList();
        Assert.Equal(new[] { 0, 450, 1400, 1850, 2800, 3250, 4200, 4650 }, basic); // 0.8 s on = two pulses

        var rapid = VibrationPatterns.Rapid.Pulses(3000).ToList();
        Assert.All(rapid.Zip(rapid.Skip(1)), p => Assert.True(p.Second - p.First >= VibrationPattern.IosPulseGapMs));

        var heartbeat = VibrationPatterns.Heartbeat.Pulses(3000).ToList();
        Assert.Equal(new[] { 0, 450, 1300, 1750, 2600 }, heartbeat); // the dub waits for the lub's buzz to end

        Assert.All(VibrationPatterns.All, p => Assert.NotEmpty(p.Pulses(20_000)));
    }

    [Fact]
    public void Browser_sequence_ends_on_a_whole_loop_so_it_can_repeat()
    {
        var sos = VibrationPatterns.Sos.WebSequence(60_000);
        Assert.Equal(7 * 18, sos.Count); // seven whole loops fit in the 128 entries a browser takes
        Assert.Equal(new[] { 150, 150, 150, 150, 150, 450, 450, 150 }, sos.Take(8));
        Assert.Equal(0, VibrationPatterns.Sos.WebRepeatFrom);

        var basic = VibrationPatterns.Basic.WebSequence(60_000);
        Assert.True(basic.Sum() >= 60_000);

        var rising = VibrationPatterns.Rising.WebSequence(60_000);
        Assert.Equal(12, VibrationPatterns.Rising.WebRepeatFrom); // the soft start plays once
        Assert.Equal(new[] { 100, 3900 }, rising.Take(2));
        Assert.All(rising.Skip(12).Chunk(2), beat => Assert.Equal(new[] { 800, 600 }, beat));

        Assert.Equal(VibrationPatterns.Sos.Steps.Take(2).SelectMany(s => new[] { s.OnMs, s.OffMs }), VibrationPatterns.Sos.WebSequence(500)); // a short preview stops after the beat that passes the time
    }
}

/// <summary>M27: imported sounds.</summary>
public class SoundLibraryTests
{
    private static readonly byte[] Id3Mp3 = Mp3Bytes(id3: true);
    private static readonly byte[] FrameMp3 = Mp3Bytes(id3: false);
    private readonly InMemoryKeyValueStore _store = new();
    private readonly InMemorySoundFileStore _files = new();
    private readonly FakeTimeProvider _clock = new(Ams(2026, 12, 11, 9));

    private SoundLibrary Library() => new(_store, _files, _clock);

    /// <summary>Two silent MPEG-1 Layer III frames (128 kbps, 44.1 kHz: 417 bytes each), after an ID3 tag if asked.</summary>
    private static byte[] Mp3Bytes(bool id3)
    {
        var frame = new byte[417];
        frame[0] = 0xFF;
        frame[1] = 0xFB;
        frame[2] = 0x90;
        frame[3] = 0x64;
        byte[] tag = id3 ? [.. "ID3"u8, 4, 0, 0, 0, 0, 0, 5, 1, 2, 3, 4, 5] : [];
        return [.. tag, .. frame, .. frame];
    }

    [Fact]
    public async Task An_mp3_is_kept_and_survives_a_restart()
    {
        var library = Library();
        var changed = 0;
        library.Changed += () => changed++;

        var sound = await library.AddAsync("  Morning\n song  ", new MemoryStream(Id3Mp3), 187.54, SoundOrigin.Link, "youtube.com");

        Assert.Equal("Morning song", sound.Name);
        Assert.Equal(187.5, sound.DurationSeconds);
        Assert.Equal(Id3Mp3.Length, sound.Bytes);
        Assert.Equal(Id3Mp3, _files.Files[sound.Id]);
        Assert.Equal($"custom:{sound.Id:N}", sound.Key);
        Assert.Same(sound, library.Find(sound.Key));
        Assert.Equal(1, changed);

        var again = Library();
        await again.EnsureLoadedAsync();
        Assert.Equal(sound, Assert.Single(again.All));
    }

    [Fact]
    public async Task Anything_but_an_mp3_is_refused_and_nothing_is_kept()
    {
        var library = Library();

        var notMp3 = await Assert.ThrowsAsync<SoundImportException>(() =>
            library.AddAsync("x", new MemoryStream("<html>hello</html>"u8.ToArray()), 3, SoundOrigin.File));
        Assert.Equal(SoundImportError.NotAudio, notMp3.Error);

        var tooLong = await Assert.ThrowsAsync<SoundImportException>(() =>
            library.AddAsync("x", new MemoryStream(Id3Mp3), SoundLimits.MaxDuration.TotalSeconds + 60, SoundOrigin.File));
        Assert.Equal(SoundImportError.TooLong, tooLong.Error);

        var tooLarge = await Assert.ThrowsAsync<SoundImportException>(() =>
            library.AddAsync("x", new MemoryStream(new byte[SoundLimits.MaxBytes + 1]), 3, SoundOrigin.File));
        Assert.Equal(SoundImportError.TooLarge, tooLarge.Error);

        Assert.Empty(library.All);
        Assert.Empty(_files.Files);
        Assert.Empty(await _store.GetAllAsync(SoundLibrary.Collection));
    }

    [Fact]
    public async Task A_bare_mpeg_frame_counts_as_mp3_too()
    {
        var sound = await Library().AddAsync(null, new MemoryStream(FrameMp3), 1, SoundOrigin.Video, fallbackName: "Clip");

        Assert.Equal("Clip", sound.Name);
        Assert.Equal(SoundOrigin.Video, sound.Origin);
    }

    [Fact]
    public void One_frame_header_by_chance_is_not_an_mp3()
    {
        Assert.Equal(417, Mp3.FrameLength(FrameMp3, 0));
        Assert.Equal(15, Mp3.Id3Length(Id3Mp3));
        Assert.True(Mp3.LooksLikeMp3(Id3Mp3));
        Assert.True(Mp3.LooksLikeMp3(FrameMp3));

        // A WAV whose samples happen to contain a frame header, but no second frame where the first one ends.
        byte[] wav = [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVEfmt "u8, .. new byte[100], 0xFF, 0xFB, 0x90, 0x64, .. new byte[2000]];
        Assert.False(Mp3.LooksLikeMp3(wav));
        Assert.False(Mp3.LooksLikeMp3(FrameMp3.AsSpan(0, 420))); // cut off before the second frame
        Assert.False(Mp3.LooksLikeMp3([.. "ID3"u8, 4, 0, 0, 0, 0, 0x7F])); // a tag and nothing after it
        Assert.False(Mp3.LooksLikeMp3([0xFF, 0xFF, 0xFF, 0xFF]));
        Assert.False(Mp3.LooksLikeMp3([]));
    }

    [Fact]
    public async Task Rename_and_delete()
    {
        var library = Library();
        var sound = await library.AddAsync("Rooster", new MemoryStream(Id3Mp3), 4, SoundOrigin.File);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await library.RenameAsync(sound.Id, "Rooster, louder");
        var renamed = Assert.Single(library.All);
        Assert.Equal("Rooster, louder", renamed.Name);
        Assert.True(renamed.UpdatedAt > renamed.CreatedAt);

        await library.RenameAsync(sound.Id, "   "); // empty keeps the old name
        Assert.Equal("Rooster, louder", Assert.Single(library.All).Name);

        await library.DeleteAsync(sound.Id);
        Assert.Empty(library.All);
        Assert.Empty(_files.Files);
        Assert.Null(library.Find(sound.Key));

        var again = Library();
        await again.EnsureLoadedAsync();
        Assert.Empty(again.All);
    }

    [Fact]
    public void Names_are_one_tidy_line()
    {
        Assert.Equal("a b c", SoundLibrary.CleanName(" a\tb\r\n\u0007c ", "x"));
        Assert.Equal("x", SoundLibrary.CleanName("\n\n", "x"));
        var longName = SoundLibrary.CleanName(new string('a', 200), "x");
        Assert.Equal(SoundLimits.MaxNameLength, longName.Length);
        Assert.EndsWith("…", longName);
    }

    [Fact]
    public void Imported_sounds_stay_on_the_device()
    {
        Assert.False(SyncCollections.IsAcceptedByServer(SoundLibrary.Collection));
        Assert.DoesNotContain(SoundLibrary.Collection, SyncCollections.Documents);
    }

    [Fact]
    public void Custom_sound_keys()
    {
        var id = Guid.NewGuid();
        var key = AlarmSounds.CustomKey(id);

        Assert.True(AlarmSounds.TryCustomId(key, out var parsed));
        Assert.Equal(id, parsed);
        Assert.True(AlarmSounds.IsCustom(key));
        Assert.False(AlarmSounds.IsBundled(key));
        Assert.True(AlarmSounds.IsBundled("pulse"));
        Assert.False(AlarmSounds.IsCustom("pulse"));
        Assert.False(AlarmSounds.TryCustomId("custom:not-a-guid", out _));
        Assert.False(AlarmSounds.TryCustomId(null, out _));
        Assert.Equal("alarm_sunrise.wav", AlarmSounds.FileName(key)); // a system sound file can only be a bundled one
    }

    [Theory]
    [InlineData("https://youtu.be/abc123", "https://youtu.be/abc123", "youtube.com")]
    [InlineData("Listen: https://m.soundcloud.com/a/b?si=x  ", "https://m.soundcloud.com/a/b?si=x", "soundcloud.com")]
    [InlineData("https://music.youtube.com/watch?v=x", "https://music.youtube.com/watch?v=x", "youtube.com")]
    [InlineData("http://cdn.example.com/a.mp3", "http://cdn.example.com/a.mp3", "cdn.example.com")]
    [InlineData("https://www.example.com/", "https://www.example.com/", "example.com")]
    [InlineData("https://m.co/x", "https://m.co/x", "m.co")]
    public void Links_are_found_in_shared_text_and_named_by_their_site(string text, string link, string site)
    {
        Assert.True(SoundImportApi.TryParseLink(text, out var uri));
        Assert.Equal(link, uri!.OriginalString);
        Assert.Equal(site, SoundImportApi.Site(uri));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("just words")]
    [InlineData("ftp://example.com/a.mp3")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://user:pass@example.com/a.mp3")]
    [InlineData("javascript:alert(1)")]
    public void Anything_but_a_web_link_is_refused(string? text)
    {
        Assert.False(SoundImportApi.TryParseLink(text, out var uri));
        Assert.Null(uri);
    }

    [Fact]
    public void A_very_long_link_is_refused()
    {
        Assert.False(SoundImportApi.TryParseLink("https://example.com/" + new string('a', 2000), out _));
    }
}

/// <summary>M27: an alarm's vibration pattern and imported sound reach the ring.</summary>
public class AlarmVibrationTests
{
    private static readonly DateTimeOffset Now = Ams(2026, 12, 1, 6);

    [Fact]
    public void Alarms_from_before_M27_read_as_basic()
    {
        var json = $$"""{"id":"{{Guid.NewGuid()}}","time":"07:00:00","vibrate":true}""";
        var alarm = JsonSerializer.Deserialize(json, CoreJson.Default.Alarm)!;

        Assert.Null(alarm.Vibration);
        Assert.Equal("basic", VibrationPatterns.Effective(alarm.Vibrate, alarm.Vibration));
    }

    [Fact]
    public void A_ring_carries_its_pattern_and_none_when_vibration_is_off()
    {
        var sos = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Vibrate = true, Vibration = "sos" };
        var silent = new Alarm { Id = Guid.NewGuid(), Time = new(8, 0), Vibrate = false, Vibration = "sos" };

        var rings = AlarmPlanner.Plan([sos, silent], new AlarmRuntime(), Now, Amsterdam, _ => "Alarm", RingStyle.Single);

        Assert.Equal("sos", rings.Single(r => r.AlarmId == sos.Id).Vibration);
        Assert.Null(rings.Single(r => r.AlarmId == silent.Id).Vibration);

        var playing = new RingingSound(sos.Id, "Alarm", "pulse", true, false, false, "sos");
        Assert.Same(VibrationPatterns.Sos, playing.Pattern);
        Assert.Null((playing with { Vibrate = false }).Pattern);
    }

    [Fact]
    public void System_alarms_play_the_file_the_phone_made_for_an_imported_sound()
    {
        var key = AlarmSounds.CustomKey(Guid.NewGuid());
        var alarm = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Sound = key, Mission = new MissionSettings { Kind = MissionKind.None, Count = 0 } };
        var rings = AlarmPlanner.Plan([alarm], new AlarmRuntime(), Now, Amsterdam, _ => "Alarm", RingStyle.SystemAlarms);

        Assert.Equal("alarm_sunrise.wav", AlarmPlanner.SystemAlarms(rings, Now, "{0}")[0].Sound);
        var own = AlarmPlanner.SystemAlarms(rings, Now, "{0}", soundFile: k => k == key ? "oncue_clip.caf" : AlarmSounds.FileName(k));
        Assert.Equal("oncue_clip.caf", own[0].Sound);
        Assert.NotEqual(AlarmPlanner.SystemAlarms(rings, Now, "{0}")[0].Id, own[0].Id); // another sound is another system alarm
    }

    [Fact]
    public void A_wake_up_alarm_keeps_a_pattern_the_user_picked_and_follows_the_rule_otherwise()
    {
        var day = new DateOnly(2026, 12, 2);
        var link = new WakeUpLink
        {
            RuleId = Guid.NewGuid(), Day = day, Index = 0, Count = 1, EventId = "e", EventTitle = "Work",
            EventStart = Ams(2026, 12, 2, 9),
        };
        var baseline = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Date = day, WakeUp = link, Vibration = "waltz" };

        var edited = WakeUpPlanner.RecordEdits(baseline, baseline with { Vibration = "rapid" }, Amsterdam);
        Assert.True(edited.WakeUp!.Edits.HasFlag(WakeUpEdits.Vibrate));

        var ruleChanged = baseline with { Vibration = "long" };
        Assert.Equal("rapid", WakeUpPlanner.Merge(ruleChanged, edited, Now, Amsterdam).Vibration);
        Assert.Equal("long", WakeUpPlanner.Merge(ruleChanged, baseline, Now, Amsterdam).Vibration);
    }
}

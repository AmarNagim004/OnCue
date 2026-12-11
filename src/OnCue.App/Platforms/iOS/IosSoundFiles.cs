using System.Runtime.InteropServices;
using AudioToolbox;
using AVFoundation;
using Foundation;
using OnCue.Core.Alarms;
using OnCue.Services;

namespace OnCue;

/// <summary>
/// Imported alarm sounds on the iPhone (M27, DECISIONS §36). OnCue's own ring plays the whole MP3
/// (<see cref="MauiSoundFileStore"/>). Notifications and system alarms (AlarmKit) only play a sound file from the app
/// bundle or <c>Library/Sounds</c>, in a PCM format and at most 30 seconds long (a longer one plays the default
/// sound), so each imported sound also gets a 29-second CAF clip there, fading out at the end.
/// </summary>
internal static class IosSoundFiles
{
    private const double ClipSeconds = 29;
    private const double FadeSeconds = 1;
    private const uint Chunk = 16384;

    private static string Folder =>
        Path.Combine(NSSearchPath.GetDirectories(NSSearchPathDirectory.LibraryDirectory, NSSearchPathDomain.User)[0], "Sounds");

    private static string ClipName(Guid id) => $"oncue_{id:N}.caf";

    private static string ClipPath(Guid id) => Path.Combine(Folder, ClipName(id));

    /// <summary>
    /// The file a notification or system alarm plays for a sound key: the clip of an imported sound when it's on this
    /// phone, otherwise the bundled sound (the default one for an imported key).
    /// </summary>
    public static string SystemFileName(string key) =>
        AlarmSounds.TryCustomId(key, out var id) && File.Exists(ClipPath(id)) ? ClipName(id) : AlarmSounds.FileName(key);

    /// <summary>Writes the clip of an imported sound (16-bit PCM, the MP3's rate and channels). Failing leaves none: the default sound plays.</summary>
    public static void MakeClip(Guid id, string mp3Path)
    {
        var path = ClipPath(id);
        var temp = Path.Combine(Folder, $"oncue_{id:N}.part.caf");
        try
        {
            Directory.CreateDirectory(Folder);
            using var input = new AVAudioFile(NSUrl.FromFilename(mp3Path), out var error);
            if (error is not null)
            {
                Console.WriteLine($"OnCue sound clip: can't read the MP3: {error.LocalizedDescription}");
                return;
            }

            var format = input.ProcessingFormat;
            var rate = format.SampleRate;
            var total = (long)Math.Min(input.Length, rate * ClipSeconds);
            var fadeFrom = input.Length > total ? total - (long)(rate * FadeSeconds) : long.MaxValue;
            var settings = new AudioSettings
            {
                Format = AudioFormatType.LinearPCM,
                SampleRate = rate,
                NumberChannels = (int)format.ChannelCount,
                LinearPcmBitDepth = 16,
                LinearPcmFloat = false,
                LinearPcmBigEndian = false,
            };

            using (var output = new AVAudioFile(NSUrl.FromFilename(temp), settings, AVAudioCommonFormat.PCMFloat32, false, out error))
            {
                if (error is not null)
                {
                    Console.WriteLine($"OnCue sound clip: can't write: {error.LocalizedDescription}");
                    return;
                }

                using var buffer = new AVAudioPcmBuffer(format, Chunk);
                long written = 0;
                while (written < total)
                {
                    if (!input.ReadIntoBuffer(buffer, (uint)Math.Min(Chunk, total - written), out error) || buffer.FrameLength == 0)
                    {
                        break;
                    }

                    if (written + buffer.FrameLength > fadeFrom)
                    {
                        FadeOut(buffer, (int)format.ChannelCount, written, fadeFrom, total);
                    }

                    if (!output.WriteFromBuffer(buffer, out error))
                    {
                        Console.WriteLine($"OnCue sound clip: write failed: {error?.LocalizedDescription}");
                        return;
                    }

                    written += buffer.FrameLength;
                }
            }

            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"OnCue sound clip: {ex.Message}");
        }
        finally
        {
            TryDelete(temp);
        }
    }

    public static void DeleteClip(Guid id) => TryDelete(ClipPath(id));

    private const string SilentName = "oncue_silent.caf";

    /// <summary>
    /// Two seconds of silence for the system alarm of a ring OnCue rings itself: the full-screen alarm still shows,
    /// without turning OnCue's sound down to the ringer volume. Written once; null when it can't be (the alarm keeps
    /// its sound).
    /// </summary>
    public static string? SilentFileName()
    {
        var path = Path.Combine(Folder, SilentName);
        if (File.Exists(path))
        {
            return SilentName;
        }

        var temp = Path.Combine(Folder, "oncue_silent.part.caf");
        try
        {
            Directory.CreateDirectory(Folder);
            const double rate = 44100;
            const int frames = 2 * (int)rate;
            var settings = new AudioSettings
            {
                Format = AudioFormatType.LinearPCM,
                SampleRate = rate,
                NumberChannels = 1,
                LinearPcmBitDepth = 16,
                LinearPcmFloat = false,
                LinearPcmBigEndian = false,
            };

            using (var output = new AVAudioFile(NSUrl.FromFilename(temp), settings, AVAudioCommonFormat.PCMFloat32, false, out var error))
            {
                if (error is not null)
                {
                    Console.WriteLine($"OnCue silent clip: can't write: {error.LocalizedDescription}");
                    return null;
                }

                using var format = new AVAudioFormat(AVAudioCommonFormat.PCMFloat32, rate, 1, false);
                using var buffer = new AVAudioPcmBuffer(format, frames) { FrameLength = frames };
                Marshal.Copy(new float[frames], 0, Marshal.ReadIntPtr(buffer.FloatChannelData), frames);
                if (!output.WriteFromBuffer(buffer, out error))
                {
                    Console.WriteLine($"OnCue silent clip: write failed: {error?.LocalizedDescription}");
                    return null;
                }
            }

            File.Move(temp, path, overwrite: true);
            return SilentName;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"OnCue silent clip: {ex.Message}");
            return null;
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Lowers the frames of <paramref name="buffer"/> (starting at frame <paramref name="at"/>) that fall in the fade.</summary>
    private static void FadeOut(AVAudioPcmBuffer buffer, int channels, long at, long fadeFrom, long end)
    {
        var frames = (int)buffer.FrameLength;
        var samples = new float[frames];
        for (var c = 0; c < channels; c++)
        {
            var data = Marshal.ReadIntPtr(buffer.FloatChannelData, c * IntPtr.Size);
            Marshal.Copy(data, samples, 0, frames);
            for (var i = 0; i < frames; i++)
            {
                var frame = at + i;
                if (frame >= fadeFrom)
                {
                    samples[i] *= (float)Math.Clamp((end - frame) / (double)(end - fadeFrom), 0, 1);
                }
            }

            Marshal.Copy(samples, 0, data, frames);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

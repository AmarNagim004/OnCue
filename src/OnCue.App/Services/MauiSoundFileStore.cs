using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;

namespace OnCue.Services;

/// <summary>
/// Imported alarm sounds (M27, DECISIONS §36) as MP3 files in <c>{AppDataDirectory}/imported-sounds</c> (Android:
/// files/, iOS: Library/; not Library/Sounds, where the iPhone keeps their 30-second clips for notifications and
/// system alarms, <c>IosSoundFiles</c>). The ringing code finds them by key through <see cref="FileFor"/>, also when
/// nothing else of the app is running (Android's ring service).
/// </summary>
internal sealed class MauiSoundFileStore : ISoundFileStore
{
    private static string Folder => Path.Combine(FileSystem.AppDataDirectory, "imported-sounds");

    private static string PathFor(Guid id) => Path.Combine(Folder, id.ToString("N") + ".mp3");

    /// <summary>The MP3 of an imported sound key, or null for a bundled key or a sound that isn't on this device.</summary>
    public static string? FileFor(string? soundKey) =>
        AlarmSounds.TryCustomId(soundKey, out var id) && File.Exists(PathFor(id)) ? PathFor(id) : null;

    public async Task SaveAsync(Guid id, byte[] mp3, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Folder);
        var path = PathFor(id);
        var temp = path + ".part";
        await File.WriteAllBytesAsync(temp, mp3, cancellationToken).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
#if IOS
        // Notifications and system alarms play at most 30 seconds of PCM from Library/Sounds.
        await Task.Run(() => IosSoundFiles.MakeClip(id, path), cancellationToken).ConfigureAwait(false);
#endif
    }

    public Task DeleteAsync(Guid id)
    {
        File.Delete(PathFor(id));
#if IOS
        IosSoundFiles.DeleteClip(id);
#endif
        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(Guid id) => Task.FromResult(File.Exists(PathFor(id)));
}

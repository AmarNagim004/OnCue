using System.Text.Json;
using Foundation;
using OnCue.Core.Abstractions;
using OnCue.Core.Widgets;

namespace OnCue;

/// <summary>
/// The iOS side of the widgets (M25, DECISIONS §33): writes <c>widgets.json</c> into the App Group shared with the
/// widget extension (src/OnCue.Widgets) and reloads the widgets through the Swift bridge. Ticks made in the widget
/// wait in <c>actions.json</c> until OnCue takes them. Without the App Group (a sideload that didn't register it)
/// there are no widgets: <see cref="Supported"/> is false.
/// </summary>
public sealed class IosWidgetHost : IWidgetHost
{
    private const string SnapshotFile = "widgets.json";
    private const string ActionsFile = "actions.json";

    private static readonly Lazy<string?> Container = new(FindContainer);

    public bool Supported => Container.Value is not null;

    public Task WriteAsync(string json)
    {
        if (Container.Value is not { } dir)
        {
            return Task.CompletedTask;
        }

        // Readable before the first unlock after a restart too, for the lock-screen widgets.
        using var data = NSData.FromString(json, NSStringEncoding.UTF8);
        if (!data.Save(NSUrl.FromFilename(Path.Combine(dir, SnapshotFile)),
                NSDataWritingOptions.Atomic | NSDataWritingOptions.FileProtectionCompleteUntilFirstUserAuthentication, out var error))
        {
            throw new IOException(error?.LocalizedDescription ?? "widgets.json could not be written");
        }

        return Task.CompletedTask;
    }

    public void Reload(WidgetKinds kinds)
    {
        if (kinds.HasFlag(WidgetKinds.UpNext))
        {
            IosAlarmKit.ReloadWidgets("OnCueUpNext");
        }

        if (kinds.HasFlag(WidgetKinds.Alarm))
        {
            IosAlarmKit.ReloadWidgets("OnCueAlarm");
        }

        if (kinds.HasFlag(WidgetKinds.Tasks))
        {
            IosAlarmKit.ReloadWidgets("OnCueTasks");
        }
    }

    /// <summary>Takes the queued ticks: the file is moved aside first, so a tick made meanwhile starts a new queue.</summary>
    public Task<IReadOnlyList<WidgetAction>> TakeActionsAsync()
    {
        if (Container.Value is not { } dir)
        {
            return Task.FromResult<IReadOnlyList<WidgetAction>>([]);
        }

        var path = Path.Combine(dir, ActionsFile);
        var taking = path + ".taking";
        var actions = new List<WidgetAction>();
        try
        {
            if (!File.Exists(path))
            {
                return Task.FromResult<IReadOnlyList<WidgetAction>>([]);
            }

            File.Move(path, taking, overwrite: true);
            using var doc = JsonDocument.Parse(File.ReadAllText(taking));
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                // Task ids are written without dashes ("N"); System.Text.Json's Guid only reads "D".
                if (item.TryGetProperty("taskId", out var id) && Guid.TryParse(id.GetString(), out var taskId)
                    && item.TryGetProperty("done", out var done) && item.TryGetProperty("at", out var at))
                {
                    actions.Add(new WidgetAction(taskId, done.GetBoolean(), at.GetInt64()));
                }
            }
        }
        catch (Exception)
        {
            // A damaged queue is dropped: the widget shows the app's state again with the next snapshot.
        }
        finally
        {
            try
            {
                File.Delete(taking);
            }
            catch (IOException)
            {
            }
        }

        return Task.FromResult<IReadOnlyList<WidgetAction>>(actions);
    }

    /// <summary>
    /// Sideloading tools may rename the group: ALTAppGroups (AltStore), then "group.{the actual bundle id}", then
    /// "group.com.oncue.app". The widget extension looks it up the same way (SharedStore.swift).
    /// </summary>
    private static string? FindContainer()
    {
        var candidates = new List<string>();
        if (NSBundle.MainBundle.ObjectForInfoDictionary("ALTAppGroups") is NSArray groups)
        {
            for (nuint i = 0; i < groups.Count; i++)
            {
                if (groups.GetItem<NSString>(i) is { } group)
                {
                    candidates.Add(group.ToString());
                }
            }
        }

        if (NSBundle.MainBundle.BundleIdentifier is { } bundleId)
        {
            candidates.Add($"group.{bundleId}");
        }

        candidates.Add("group.com.oncue.app");
        foreach (var group in candidates)
        {
            if (NSFileManager.DefaultManager.GetContainerUrl(group) is { Path: { } path })
            {
                return path;
            }
        }

        return null;
    }
}

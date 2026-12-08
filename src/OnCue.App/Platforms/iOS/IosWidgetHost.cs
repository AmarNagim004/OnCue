using System.Text.Json;
using Foundation;
using OnCue.Core.Abstractions;
using OnCue.Core.Widgets;

namespace OnCue;

/// <summary>
/// The iOS side of the widgets (M25, DECISIONS §33): writes <c>widgets.json</c> into the App Group shared with the
/// widget extension (src/OnCue.Widgets) and reloads the widgets through the Swift bridge. Ticks made in the widget
/// wait in <c>actions.json</c> until OnCue takes them. Without the App Group (a sideload that didn't register it)
/// there are no widgets: <see cref="Supported"/> is false, and Settings says so.
/// </summary>
public sealed class IosWidgetHost : IWidgetHost
{
    private const string SnapshotFile = "widgets.json";
    private const string ActionsFile = "actions.json";

    private static readonly Lazy<(string? Path, WidgetGroups Groups)> Found = new(FindContainer);

    private static string? Container => Found.Value.Path;

    public bool Supported => Container is not null;

    public WidgetGroups? Groups => Found.Value.Groups;

    public Task WriteAsync(string json)
    {
        if (Container is not { } dir)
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
        if (Container is not { } dir)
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
    /// Sideloading tools may rename the group, so the candidates come from <see cref="AppGroups.Candidates"/>: a group
    /// in both signed profiles (the app's and the widget extension's, PlugIns/OnCueWidgets.appex) first, then the
    /// rest of the app's. A container is only taken when it can be written to. The widget extension looks it up in the
    /// same order (SharedStore.swift). What was found goes to Settings (the Widgets row's i, M26).
    /// </summary>
    private static (string? Path, WidgetGroups Groups) FindContainer()
    {
        var bundle = NSBundle.MainBundle;
        var app = ProfileGroups(bundle.BundlePath) ?? [];
        var extension = ProfileGroups(Path.Combine(bundle.BundlePath, "PlugIns", "OnCueWidgets.appex"));
        var candidates = AppGroups.Candidates(app, AltStoreGroups(bundle), bundle.BundleIdentifier, extension);
        foreach (var group in candidates)
        {
            if (NSFileManager.DefaultManager.GetContainerUrl(group) is { Path: { } path } && Writable(path))
            {
                Console.WriteLine($"OnCue widgets: App Group {group} (widgets have it: {extension?.Contains(group) == true})");
                return (path, AppGroups.Describe(app, extension, group));
            }
        }

        Console.WriteLine($"OnCue widgets: no App Group (app profile {app.Count}, widgets profile {extension?.Count.ToString() ?? "none"})");
        return (null, AppGroups.Describe(app, extension, null));
    }

    /// <summary>The groups in a bundle's signed profile; null when the bundle has no profile (or isn't there).</summary>
    private static IReadOnlyList<string>? ProfileGroups(string bundlePath)
    {
        try
        {
            var path = Path.Combine(bundlePath, "embedded.mobileprovision");
            return File.Exists(path) ? AppGroups.FromProfile(File.ReadAllBytes(path)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static List<string> AltStoreGroups(NSBundle bundle)
    {
        var list = new List<string>();
        if (bundle.ObjectForInfoDictionary("ALTAppGroups") is NSArray groups)
        {
            for (nuint i = 0; i < groups.Count; i++)
            {
                if (groups.GetItem<NSObject>(i) is NSString group)
                {
                    list.Add(group.ToString());
                }
            }
        }

        return list;
    }

    /// <summary>A group the app isn't entitled to can still give a path; writing there fails.</summary>
    private static bool Writable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".oncue-probe");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

using System.Reflection;
using OnCue.Core.Abstractions;

namespace OnCue.Web.Client.Platform;

internal sealed class WebPlatformInfo : IPlatformInfo
{
    public AppPlatform Platform => AppPlatform.Web;

    // Browsers can't ring through silent mode or fire reminders while the tab is closed.
    public bool CanRingAlarms => false;

    public bool HasReliableNotifications => false;

    public string AppVersion { get; } =
        typeof(WebPlatformInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";
}

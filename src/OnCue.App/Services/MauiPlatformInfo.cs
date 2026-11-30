using OnCue.Core.Abstractions;

namespace OnCue.Services;

internal sealed class MauiPlatformInfo : IPlatformInfo
{
    public AppPlatform Platform { get; } =
        DeviceInfo.Current.Platform == DevicePlatform.iOS ? AppPlatform.iOS : AppPlatform.Android;

    public bool CanRingAlarms => true;

    public bool HasReliableNotifications => true;

    public string AppVersion => Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString;
}

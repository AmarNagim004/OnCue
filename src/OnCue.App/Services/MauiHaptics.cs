using OnCue.Core.Abstractions;
#if ANDROID
using Android.Views;
#elif IOS
using UIKit;
#endif

namespace OnCue.Services;

/// <summary>
/// Native haptics. Android uses View.PerformHapticFeedback (respects the user's system setting);
/// iOS uses the UIFeedbackGenerator family.
/// </summary>
internal sealed class MauiHaptics : IHaptics
{
    public void Play(HapticKind kind)
    {
        if (MainThread.IsMainThread)
        {
            PlayOnMain(kind);
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(() => PlayOnMain(kind));
        }
    }

#if ANDROID
    private static void PlayOnMain(HapticKind kind)
    {
        var view = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window?.DecorView;
        if (view is null)
        {
            return;
        }

        var constant = kind switch
        {
            HapticKind.Selection => OperatingSystem.IsAndroidVersionAtLeast(34) ? FeedbackConstants.SegmentFrequentTick : FeedbackConstants.ClockTick,
            HapticKind.Impact => FeedbackConstants.ContextClick,
            HapticKind.Success => OperatingSystem.IsAndroidVersionAtLeast(30) ? FeedbackConstants.Confirm : FeedbackConstants.LongPress,
            HapticKind.Error => OperatingSystem.IsAndroidVersionAtLeast(30) ? FeedbackConstants.Reject : FeedbackConstants.LongPress,
            _ => FeedbackConstants.ContextClick,
        };
        view.PerformHapticFeedback(constant);
    }
#elif IOS
    private static readonly UISelectionFeedbackGenerator Selection = new();
#pragma warning disable CA1422 // The style-only constructor still works on 17.5+; the view-bound replacement needs a view we may not have.
    private static readonly UIImpactFeedbackGenerator Impact = new(UIImpactFeedbackStyle.Medium);
#pragma warning restore CA1422
    private static readonly UINotificationFeedbackGenerator Notification = new();

    private static void PlayOnMain(HapticKind kind)
    {
        switch (kind)
        {
            case HapticKind.Selection:
                Selection.SelectionChanged();
                break;
            case HapticKind.Impact:
                Impact.ImpactOccurred();
                break;
            case HapticKind.Success:
                Notification.NotificationOccurred(UINotificationFeedbackType.Success);
                break;
            case HapticKind.Error:
                Notification.NotificationOccurred(UINotificationFeedbackType.Error);
                break;
        }
    }
#else
    private static void PlayOnMain(HapticKind kind)
    {
    }
#endif
}

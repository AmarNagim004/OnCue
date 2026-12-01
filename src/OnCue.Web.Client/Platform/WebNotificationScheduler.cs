using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using OnCue.Core.Abstractions;
using OnCue.Core.Reminders;
using OnCue.UI.Resources;

namespace OnCue.Web.Client.Platform;

/// <summary>
/// Reminders in the browser: the Notifications API through the service worker, with timers in the page
/// (wwwroot/js/notify.js). They only arrive while the site or PWA is open, which the UI tells the user.
/// </summary>
internal sealed class WebNotificationScheduler(IJSRuntime js, IServiceProvider services, IStringLocalizer<Strings> L)
    : INotificationScheduler, IDisposable
{
    private Task<IJSObjectReference>? _module;
    private DotNetObjectReference<WebNotificationScheduler>? _self;

    /// <summary>Page timers have no hard limit; this keeps the two-week window small.</summary>
    public int Capacity => 100;

    private Task<IJSObjectReference> Module() => _module ??= LoadAsync();

    private async Task<IJSObjectReference> LoadAsync()
    {
        var module = await js.InvokeAsync<IJSObjectReference>("import", "./js/notify.js");
        _self = DotNetObjectReference.Create(this);
        await module.InvokeVoidAsync("init", _self, new { snooze = L["Notify_Snooze"].Value, gotIt = L["Notify_GotIt"].Value });
        return module;
    }

    public async Task<NotificationAccess> GetAccessAsync() => Map(await (await Module()).InvokeAsync<string>("access"));

    public async Task<NotificationAccess> RequestAccessAsync() => Map(await (await Module()).InvokeAsync<string>("request"));

    public Task<bool> OpenSettingsAsync() => Task.FromResult(false); // browsers have no deep link to site settings

    public async Task<IReadOnlyCollection<int>> GetPendingIdsAsync() => await (await Module()).InvokeAsync<int[]>("pending");

    // Cast to object: an object[] passed to the params array would be spread into separate JS arguments.
    public async Task ScheduleAsync(IReadOnlyList<PlannedNotification> items) =>
        await (await Module()).InvokeVoidAsync("schedule", (object)items.Select(ToJs).ToArray());

    public async Task CancelAsync(IReadOnlyCollection<int> ids) => await (await Module()).InvokeVoidAsync("cancel", ids.ToArray());

    public async Task ClearDeliveredAsync(IReadOnlyCollection<int> ids) => await (await Module()).InvokeVoidAsync("clear", ids.ToArray());

    public async Task ShowNowAsync(PlannedNotification item) => await (await Module()).InvokeVoidAsync("show", ToJs(item));

    /// <summary>A notification or one of its buttons was clicked (relayed by the service worker).</summary>
    [JSInvokable]
    public Task OnResponse(string action, string key, string? eventId)
    {
        var mapped = action switch
        {
            "snooze" => ReminderAction.Snooze,
            "gotit" => ReminderAction.GotIt,
            _ => ReminderAction.Open,
        };
        return services.GetRequiredService<ReminderService>().HandleAsync(new ReminderResponse(mapped, key, eventId));
    }

    private static object ToJs(PlannedNotification p) => new
    {
        id = p.Id,
        kind = p.Kind.ToString(),
        key = p.Key,
        eventId = p.EventId,
        fireAt = p.FireAt.ToUnixTimeMilliseconds(),
        title = p.Title,
        body = p.Body,
        silent = p.Silent,
    };

    private static NotificationAccess Map(string state) => state switch
    {
        "granted" => NotificationAccess.Granted,
        "denied" => NotificationAccess.Denied,
        "unsupported" => NotificationAccess.Unsupported,
        _ => NotificationAccess.NotAsked,
    };

    public void Dispose() => _self?.Dispose();
}

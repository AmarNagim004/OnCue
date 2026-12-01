using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using OnCue.Core.Abstractions;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;
using OnCue.UI;
using OnCue.Web.Client.Platform;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.Services.AddOnCueUi();

// Platform services (browser)
builder.Services.AddSingleton<IPlatformInfo, WebPlatformInfo>();
builder.Services.AddSingleton<IHaptics, WebHaptics>();
builder.Services.AddSingleton<ISystemChrome, WebSystemChrome>();
builder.Services.AddSingleton<StorageModule>();
builder.Services.AddSingleton<IKeyValueStore, IndexedDbKeyValueStore>();
builder.Services.AddSingleton<ISecureStore, WebSecureStore>();
builder.Services.AddSingleton<IClipboard, WebClipboard>();
builder.Services.AddSingleton<INotificationScheduler, WebNotificationScheduler>();
builder.Services.AddSingleton<IAlarmScheduler, WebAlarmScheduler>();
builder.Services.AddSingleton<IMotionSensors, WebMotionSensors>();
builder.Services.AddSingleton<ICalendarFetcher>(_ =>
    new ProxyCalendarFetcher(new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) }));

await builder.Build().RunAsync();

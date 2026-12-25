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
builder.Services.AddSingleton<IndexedDbKeyValueStore>();
builder.Services.AddSingleton<WebSecureStore>();
builder.Services.AddOnCueStorage(sp => sp.GetRequiredService<IndexedDbKeyValueStore>(), sp => sp.GetRequiredService<WebSecureStore>());
builder.Services.AddSingleton<IAccountPlatform>(sp =>
    new WebAccountPlatform(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>(), sp.GetRequiredService<StorageModule>(),
        new Uri(builder.HostEnvironment.BaseAddress)));
builder.Services.AddSingleton<IClipboard, WebClipboard>();
builder.Services.AddSingleton<INotificationScheduler, WebNotificationScheduler>();
builder.Services.AddSingleton<WebSoundFileStore>();
builder.Services.AddSingleton<ISoundFileStore>(sp => sp.GetRequiredService<WebSoundFileStore>());
builder.Services.AddSingleton<IAlarmScheduler, WebAlarmScheduler>();
builder.Services.AddSingleton<IMotionSensors, WebMotionSensors>();
builder.Services.AddSingleton<ICalendarFetcher>(_ =>
    new ProxyCalendarFetcher(new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) }));
builder.Services.AddSingleton<WebLanguageStore>();
builder.Services.AddSingleton<ILanguageStore>(sp => sp.GetRequiredService<WebLanguageStore>());

var host = builder.Build();

// The language must be set before the first render; RunAsync then loads that culture's satellite assemblies.
var language = host.Services.GetRequiredService<WebLanguageStore>();
OnCue.UI.Services.AppLanguage.Initialize(language.Saved, language.Device);

await host.RunAsync();

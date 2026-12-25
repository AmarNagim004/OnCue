using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Accounts;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;

namespace OnCue.Core.Tests.Accounts;

/// <summary>M15: which writes are recorded for the account, and how server changes meet local ones.</summary>
public sealed class SyncingStoreTests
{
    private readonly InMemoryKeyValueStore _raw = new();
    private readonly InMemorySecureStore _rawSecrets = new();
    private readonly SyncingKeyValueStore _store;
    private readonly SyncingSecureStore _secrets;

    public SyncingStoreTests()
    {
        _store = new SyncingKeyValueStore(_raw, new FakeTimeProvider());
        _secrets = new SyncingSecureStore(_rawSecrets, _store);
    }

    [Fact]
    public async Task Nothing_is_recorded_while_signed_out()
    {
        await _store.WriteAsync(CalendarStore.SourcesCollection, [new("a", "{}")], []);
        Assert.Empty(await _store.ReadOutboxAsync());
        Assert.Single(await _raw.GetAllAsync(CalendarStore.SourcesCollection));
    }

    [Fact]
    public async Task Synced_collections_are_recorded_device_state_is_not()
    {
        _store.Tracking = true;
        var changed = 0;
        _store.LocalChanged += () => changed++;

        await _store.WriteAsync("alarms", [new("a", "{\"x\":1}")], ["b"]);
        await _store.WriteAsync("alarmruntime", [new("runtime", "{}")], []);
        await _store.WriteAsync("reminders", [new("state", "{}")], []);

        var outbox = await _store.ReadOutboxAsync();
        Assert.Equal(2, outbox.Count);
        Assert.Contains(outbox, e => e is { Collection: "alarms", Id: "a", Json: "{\"x\":1}", Deleted: false });
        Assert.Contains(outbox, e => e is { Collection: "alarms", Id: "b", Deleted: true });
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task Calendar_links_are_recorded_without_their_value_and_tokens_never()
    {
        _store.Tracking = true;
        var key = CalendarSyncService.SecretKeyFor(Guid.NewGuid());
        await _secrets.SetAsync(key, "https://example.test/feed.ics?token=SECRET");
        await _secrets.SetAsync(AccountService.TokensKey, "{\"accessToken\":\"x\"}");

        var entry = Assert.Single(await _store.ReadOutboxAsync());
        Assert.Equal(SyncCollections.Secrets, entry.Collection);
        Assert.Equal(key, entry.Id);
        Assert.Null(entry.Json);
        Assert.DoesNotContain(await _raw.GetAllAsync(SyncCollections.Outbox), json => json.Contains("SECRET"));
    }

    [Fact]
    public async Task Server_changes_skip_items_with_a_local_change_waiting()
    {
        _store.Tracking = true;
        await _store.WriteAsync("alarms", [new("mine", "{\"label\":\"local\"}")], []);

        var applied = await _store.ApplyRemoteAsync("alarms", [new("mine", "{\"label\":\"remote\"}"), new("other", "{}")], []);

        Assert.Equal(1, applied);
        var all = await _raw.GetEntriesAsync("alarms");
        Assert.Equal("{\"label\":\"local\"}", all.Single(e => e.Key == "mine").Value);
        Assert.Contains(all, e => e.Key == "other");
        Assert.Single(await _store.ReadOutboxAsync()); // server writes are never recorded
    }

    [Fact]
    public async Task A_push_only_clears_entries_that_were_not_rewritten_meanwhile()
    {
        _store.Tracking = true;
        await _store.WriteAsync("alarms", [new("a", "{\"v\":1}"), new("b", "{\"v\":1}")], []);
        var pushed = await _store.ReadOutboxAsync();
        await _store.WriteAsync("alarms", [new("b", "{\"v\":2}")], []); // changed while the push was on its way

        await _store.ClearOutboxAsync(pushed);

        var left = Assert.Single(await _store.ReadOutboxAsync());
        Assert.Equal("b", left.Id);
        Assert.Equal("{\"v\":2}", left.Json);
    }

    [Fact]
    public async Task A_tab_whose_account_left_writes_nothing_at_all()
    {
        _store.Tracking = true;
        _store.MayWrite = () => Task.FromResult(false);
        var key = CalendarSyncService.SecretKeyFor(Guid.NewGuid());
        await _rawSecrets.SetAsync(key, "https://example.test/theirs.ics");

        await _store.WriteAsync("alarms", [new("a", "{}")], []);
        Assert.Equal(0, await _store.ApplyRemoteAsync("alarms", [new("b", "{}")], []));
        await _secrets.SetAsync(key, "https://example.test/mine.ics");
        await _secrets.RemoveAsync(key);

        Assert.Empty(await _raw.GetAllAsync("alarms"));
        Assert.Empty(await _store.ReadOutboxAsync());
        Assert.Equal("https://example.test/theirs.ics", await _rawSecrets.GetAsync(key));
    }

    [Fact]
    public async Task Waiting_changes_of_another_account_are_dropped_older_ones_without_an_account_stay()
    {
        _store.Tracking = true;
        await _store.WriteAsync("alarms", [new("before the update", "{}")], []);
        _store.Account = "anna";
        await _store.WriteAsync("alarms", [new("anna's", "{}")], []);
        _store.Account = "bob";
        await _store.WriteAsync("alarms", [new("bob's", "{}")], []);

        await _store.DropOutboxOfOthersAsync("bob");

        Assert.Equal(["before the update", "bob's"], (await _store.ReadOutboxAsync()).Select(e => e.Id).Order());
    }
}

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using OpenOrderSystem.Core.Services.UI.Notification;
using OpenOrderSystem.Core.Services.UI.Notification.Interface;

namespace OpenOrderSystem.Core.Tests.Services.UI.Notification;

public class JsonNotificationServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("oos-notification-tests").FullName;
    private string PathF => Path.Combine(_dir, "h.json");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero));
    private JsonNotificationService New() => new(PathF, NullLogger<JsonNotificationService>.Instance, _time);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task PostAnswerAlertRoundTrip()
    {
        Guid id;
        await using (var svc = New())
        {
            var r = await svc.PostNotificationAsync("system.admin", "hello", NotificationSeverity.Issue);
            Assert.Equal(NotificationResultState.Created, r.State);
            id = r.Id;
            Assert.Equal(NotificationResultState.Updated, (await svc.ConfirmAlertAsync(id)).State);
            Assert.Equal(NotificationResultState.Unchanged, (await svc.ConfirmAlertAsync(id)).State);
            Assert.Equal(NotificationResultState.Updated, (await svc.AnswerNotificationAsync(id)).State);
            Assert.Equal(NotificationResultState.Unchanged, (await svc.AnswerNotificationAsync(id)).State);
            Assert.Equal(NotificationResultState.NotFound, (await svc.AnswerNotificationAsync(Guid.NewGuid())).State);
        }
        await using var reloaded = New();
        var n = await reloaded.GetNotificationAsync(id);
        Assert.NotNull(n);
        Assert.NotNull(n!.AnsweredAt); Assert.NotNull(n.AlertedAt);
        Assert.Equal(NotificationSeverity.Issue, n.Severity);
    }

    [Fact]
    public async Task RecipientQueryCollectsSurfaceUserAndGroups()
    {
        await using var svc = New();
        await svc.PostNotificationAsync("system.admin", "all", NotificationSeverity.Info);
        await svc.PostNotificationAsync("system.admin:bob", "bob", NotificationSeverity.Info);
        await svc.PostNotificationAsync("system.admin:alice", "alice", NotificationSeverity.Info);
        await svc.PostNotificationAsync("system.admin:g{managers}", "mgr", NotificationSeverity.Info);
        await svc.PostNotificationAsync("system.staffTerm", "term", NotificationSeverity.Info);
        var got = await svc.GetNotificationsForRecipientAsync("system.admin", "Bob", ["Managers"]);
        Assert.Equal(new[] { "all", "bob", "mgr" }, got.Select(n => n.Content).Order());
        Assert.Single(await svc.GetNotificationsAsync("SYSTEM.STAFFTERM"));
        await Assert.ThrowsAsync<ArgumentException>(() => svc.GetNotificationsForRecipientAsync("system.admin:bob"));
    }

    [Fact]
    public async Task ConditionsDedupeEscalateAndResolve()
    {
        await using var svc = New();
        var a = await svc.RaiseConditionAsync("keyring.passthrough", "system.admin", "x", NotificationSeverity.Issue);
        var b = await svc.RaiseConditionAsync("keyring.passthrough", "system.admin", "x", NotificationSeverity.Issue);
        Assert.Equal(NotificationResultState.Created, a.State);
        Assert.Equal((a.Id, NotificationResultState.Unchanged), (b.Id, b.State));
        await svc.ConfirmAlertAsync(a.Id);
        var c = await svc.RaiseConditionAsync("keyring.passthrough", "system.admin", "x", NotificationSeverity.Critical);
        Assert.Equal((a.Id, NotificationResultState.Updated), (c.Id, c.State));
        Assert.Null((await svc.GetNotificationAsync(a.Id))!.AlertedAt); // re-alert on escalation
        Assert.Equal(NotificationResultState.Updated, (await svc.ResolveConditionAsync("keyring.passthrough")).State);
        Assert.Equal(NotificationResultState.NotFound, (await svc.ResolveConditionAsync("keyring.passthrough")).State);
        var d = await svc.RaiseConditionAsync("keyring.passthrough", "system.admin", "x", NotificationSeverity.Critical);
        Assert.Equal(NotificationResultState.Created, d.State);
        Assert.NotEqual(a.Id, d.Id);
    }

    [Fact]
    public async Task CriticalConditionCanBeDismissedAndIsReRaised()
    {
        await using var svc = New();
        var a = await svc.RaiseConditionAsync("keyring.passthrough", "system.admin", "x", NotificationSeverity.Critical);
        Assert.Equal(NotificationResultState.Updated, (await svc.AnswerNotificationAsync(a.Id)).State);
        Assert.Equal(NotificationResultState.NotFound, (await svc.ResolveConditionAsync("keyring.passthrough")).State);
        var b = await svc.RaiseConditionAsync("keyring.passthrough", "system.admin", "x", NotificationSeverity.Critical);
        Assert.Equal(NotificationResultState.Created, b.State);
        Assert.NotEqual(a.Id, b.Id);
    }

    [Fact]
    public async Task ConcurrentWritesAllPersisted()
    {
        const int count = 2000;
        await using (var svc = New())
        {
            var tasks = Enumerable.Range(0, count).Select(i => Task.Run(() =>
                svc.PostNotificationAsync("system.admin", $"n{i}", NotificationSeverity.Info))).ToArray();
            var results = await Task.WhenAll(tasks);
            Assert.Equal(count, results.Select(r => r.Id).Distinct().Count());
        }
        await using var reloaded = New();
        Assert.Equal(count, (await reloaded.GetNotificationsAsync("system.admin")).Count);
    }

    [Fact]
    public async Task DisposeDrainsQueuedWrites()
    {
        var svc = New();
        var pending = Enumerable.Range(0, 500).Select(i => svc.PostNotificationAsync("system.admin", $"n{i}", NotificationSeverity.Info)).ToList();
        await svc.DisposeAsync();
        Assert.All(pending, t => Assert.True(t.IsCompletedSuccessfully));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => svc.PostNotificationAsync("system.admin", "late", NotificationSeverity.Info));
        await using var reloaded = New();
        Assert.Equal(500, (await reloaded.GetNotificationsAsync("system.admin")).Count);
    }

    [Fact]
    public async Task PersistFailureFaultsAndLeavesStateUnchanged()
    {
        await using var svc = New();
        var ok = await svc.PostNotificationAsync("system.admin", "kept", NotificationSeverity.Info);
        Directory.CreateDirectory(PathF + ".tmp"); // temp file can't be created
        await Assert.ThrowsAsync<NotificationPersistenceException>(() => svc.PostNotificationAsync("system.admin", "lost", NotificationSeverity.Info));
        Assert.Single(await svc.GetNotificationsAsync("system.admin"));
        Directory.Delete(PathF + ".tmp");
        await svc.PostNotificationAsync("system.admin", "after", NotificationSeverity.Info);
        Assert.Equal(2, (await svc.GetNotificationsAsync("system.admin")).Count);
    }

    [Fact]
    public async Task PrunesAnsweredAfterRetentionOnly()
    {
        await using (var svc = New())
        {
            var old = await svc.PostNotificationAsync("system.admin", "old", NotificationSeverity.Info);
            await svc.PostNotificationAsync("system.admin", "open", NotificationSeverity.Info);
            await svc.AnswerNotificationAsync(old.Id);
            _time.Advance(TimeSpan.FromDays(91));
            await svc.PostNotificationAsync("system.admin", "trigger", NotificationSeverity.Info);
            var left = (await svc.GetNotificationsAsync("system.admin")).Select(n => n.Content).Order();
            Assert.Equal(new[] { "open", "trigger" }, left);
        }
    }

    [Fact]
    public async Task CorruptFileMovedAsideAndCriticalRaised()
    {
        await File.WriteAllTextAsync(PathF, "{ not json");
        await using (var svc = New())
        {
            await svc.DisposeAsync();
        }
        Assert.Single(Directory.GetFiles(_dir, "h.json.corrupt-*"));
        await using var reloaded = New();
        var n = Assert.Single(await reloaded.GetNotificationsAsync("system.admin"));
        Assert.Equal(NotificationSeverity.Critical, n.Severity);
        Assert.Equal(JsonNotificationService.CorruptHistorySourceKey, n.SourceKey);
    }

    [Fact]
    public async Task InvalidArgumentsThrowBeforeQueueing()
    {
        await using var svc = New();
        await Assert.ThrowsAsync<ArgumentException>(() => svc.PostNotificationAsync("bad target", "x", NotificationSeverity.Info));
        await Assert.ThrowsAsync<ArgumentException>(() => svc.PostNotificationAsync("system.admin", " ", NotificationSeverity.Info));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => svc.PostNotificationAsync("system.admin", "x", (NotificationSeverity)9));
    }
}

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Umbraco.Community.Automate.GitHub.Webhooks;

namespace Umbraco.Community.Automate.GitHub.Tests.Webhooks;

/// <summary>The replay guard on its own, with a fake clock.</summary>
public class WebhookReplayGuardTests
{
    private static readonly Guid A = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid B = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid C = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static (WebhookReplayGuard Guard, FakeTimeProvider Time) Create(int maxEntries = WebhookReplayGuard.DefaultMaxEntries)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 9, 30, 0, TimeSpan.Zero));
        return (new WebhookReplayGuard(time, NullLogger<WebhookReplayGuard>.Instance, maxEntries), time);
    }

    [Fact]
    public void TryAccept_SecondSightInScope_Rejected()
    {
        var (guard, _) = Create();

        Assert.True(guard.TryAccept("scope", A, out var first));
        Assert.Null(first);
        Assert.False(guard.TryAccept("scope", A, out var second));
        Assert.Contains("replay", second, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryAccept_SameIdOtherScope_Accepted()
    {
        var (guard, _) = Create();

        Assert.True(guard.TryAccept("one", A, out _));
        Assert.True(guard.TryAccept("two", A, out _));
    }

    [Fact]
    public void TryAccept_ReplayJustBeforeExpiry_StillRejected_AndAcceptedAfter()
    {
        var (guard, time) = Create();

        Assert.True(guard.TryAccept("scope", A, out _));
        time.Advance(WebhookReplayGuard.Retention - TimeSpan.FromMilliseconds(1));
        Assert.False(guard.TryAccept("scope", A, out _));
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(guard.TryAccept("scope", A, out _));
    }

    // Fail closed: a delivery the guard cannot remember is refused rather than let through unchecked.
    [Fact]
    public void TryAccept_CacheFull_RefusesNewDeliveries_AndRecoversWhenEntriesExpire()
    {
        var (guard, time) = Create(maxEntries: 2);

        Assert.True(guard.TryAccept("scope", A, out _));
        Assert.True(guard.TryAccept("scope", B, out _));
        Assert.False(guard.TryAccept("scope", C, out var reason));
        Assert.Contains("capacity", reason, StringComparison.OrdinalIgnoreCase);

        // The refused id was not remembered as accepted, and the full cache did not evict an accepted one.
        Assert.False(guard.TryAccept("scope", A, out _));

        time.Advance(WebhookReplayGuard.Retention + TimeSpan.FromSeconds(1));
        Assert.True(guard.TryAccept("scope", C, out _));
    }

    [Fact]
    public void Retention_IsBounded() => Assert.InRange(WebhookReplayGuard.Retention, TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
}

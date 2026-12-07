using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Umbraco.Community.Automate.GitHub.Webhooks;

namespace Umbraco.Community.Automate.GitHub.Tests.Webhooks;

/// <summary>The replay guard on its own, with a fake clock. It is keyed on the signed body, not the unsigned delivery id.</summary>
public class WebhookReplayGuardTests
{
    private static readonly byte[] A = Encoding.UTF8.GetBytes("{\"n\":1}");
    private static readonly byte[] B = Encoding.UTF8.GetBytes("{\"n\":2}");
    private static readonly byte[] C = Encoding.UTF8.GetBytes("{\"n\":3}");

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
    public void TryAccept_SameBodyOtherScope_Accepted()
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

        // The refused body was not remembered as accepted, and the full cache did not evict an accepted one.
        Assert.False(guard.TryAccept("scope", A, out _));

        time.Advance(WebhookReplayGuard.Retention + TimeSpan.FromSeconds(1));
        Assert.True(guard.TryAccept("scope", C, out _));
    }

    [Fact]
    public void TryAccept_SameScopeDifferentBody_Accepted()
    {
        var (guard, _) = Create();

        Assert.True(guard.TryAccept("scope", A, out _));
        Assert.True(guard.TryAccept("scope", B, out _));
    }

    // A one-byte change is a different body, so it must not collide with the first.
    [Fact]
    public void TryAccept_BodiesDifferingByOneByte_AreDifferentEntries()
    {
        var (guard, _) = Create();
        byte[] first = [1, 2, 3, 4];
        byte[] second = [1, 2, 3, 5];

        Assert.True(guard.TryAccept("scope", first, out _));
        Assert.True(guard.TryAccept("scope", second, out _));
        Assert.False(guard.TryAccept("scope", first.ToArray(), out _));
    }

    [Fact]
    public void Retention_IsBounded() => Assert.InRange(WebhookReplayGuard.Retention, TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
}

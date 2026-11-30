using System.Reflection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Coalescing;

namespace Umbraco.Community.Automate.GitHub.Tests;

public class CoalescingDispatcherTests
{
    private static readonly CoalesceSettings Window = new(CoalesceSeconds: 60, MaxWaitSeconds: 300);
    private static readonly CoalesceKey Key = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), "workflow:a/b:build.yml:main:0");

    private sealed class Rig
    {
        private int _sent;

        public Rig(FakeTimeProvider? time = null)
        {
            Time = time ?? new FakeTimeProvider();
            Logger = new FakeLogger<CoalescingDispatcher>();
            Dispatcher = new CoalescingDispatcher(Time, Logger);
        }

        public FakeTimeProvider Time { get; }
        public FakeLogger<CoalescingDispatcher> Logger { get; }
        public CoalescingDispatcher Dispatcher { get; }
        public int SentCount => Volatile.Read(ref _sent);

        public Func<Guid, CancellationToken, Task> Send => (_, _) =>
        {
            Interlocked.Increment(ref _sent);
            return Task.CompletedTask;
        };

        public EnqueueResult Enqueue(CoalesceKey? key = null, CoalesceSettings? settings = null, Func<Guid, CancellationToken, Task>? send = null) =>
            Dispatcher.Enqueue(key ?? Key, settings ?? Window, send ?? Send);
    }

    // The monotonic timer can fire a few milliseconds before the wall clock reaches FireAt (coarse timer ticks, an NTP step).
    private sealed class LaggingWallClock : FakeTimeProvider
    {
        public TimeSpan Lag { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() - Lag;
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the dispatcher.");
            await Task.Delay(5);
        }
    }

    // Review Focus 2: a bulk publish of 50 pages is one dispatch, not 50.
    [Fact]
    public async Task FiftyEnqueues_InWindow_SendOnce()
    {
        var rig = new Rig();
        var results = new List<EnqueueResult>();
        for (var i = 0; i < 50; i++)
        {
            results.Add(rig.Enqueue());
            rig.Time.Advance(TimeSpan.FromMilliseconds(400)); // 20 s in all
        }

        rig.Time.Advance(TimeSpan.FromSeconds(59));
        await rig.Dispatcher.WhenIdleAsync();
        Assert.Equal(0, rig.SentCount);

        rig.Time.Advance(TimeSpan.FromSeconds(2));
        await Until(() => rig.SentCount == 1);
        await rig.Dispatcher.WhenIdleAsync();

        Assert.Equal(1, rig.SentCount);
        Assert.False(results[0].Joined);
        Assert.All(results.Skip(1), r => Assert.True(r.Joined));
        Assert.Single(results.Select(r => r.BatchId).Distinct());
    }

    [Fact]
    public async Task Trickle_FiresAtCeiling()
    {
        var rig = new Rig();
        for (var i = 0; i < 40; i++)
        {
            rig.Enqueue(settings: new CoalesceSettings(60, 300));
            rig.Time.Advance(TimeSpan.FromSeconds(10));
        }

        await Until(() => rig.SentCount >= 1);
        await rig.Dispatcher.WhenIdleAsync();
        Assert.True(rig.SentCount >= 1);
    }

    [Fact]
    public async Task Trickle_DoesNotFireBeforeCeiling()
    {
        var rig = new Rig();
        for (var i = 0; i < 20; i++)
        {
            rig.Enqueue(settings: new CoalesceSettings(60, 300));
            rig.Time.Advance(TimeSpan.FromSeconds(10));
        }

        await rig.Dispatcher.WhenIdleAsync();
        Assert.Equal(0, rig.SentCount);
    }

    [Fact]
    public async Task TimerFiringBeforeWallClock_RearmsAndStillSends()
    {
        var time = new LaggingWallClock { Lag = TimeSpan.FromMilliseconds(40) };
        var rig = new Rig(time);
        rig.Enqueue();
        time.Advance(TimeSpan.FromSeconds(60));
        time.Lag = TimeSpan.Zero;
        time.Advance(TimeSpan.FromSeconds(1));

        await Until(() => rig.SentCount == 1);
        Assert.Equal(1, rig.SentCount);
    }

    [Fact]
    public async Task EnqueueDuringSend_StartsNewBatch()
    {
        var rig = new Rig();
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        Func<Guid, CancellationToken, Task> slow = async (_, _) =>
        {
            started.TrySetResult();
            await release.Task;
        };

        var first = rig.Enqueue(send: slow);
        rig.Time.Advance(TimeSpan.FromSeconds(61));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var second = rig.Enqueue();
        Assert.NotEqual(first.BatchId, second.BatchId);
        Assert.False(second.Joined);

        release.SetResult();
        await rig.Dispatcher.WhenIdleAsync();
    }

    [Fact]
    public async Task DifferentKeys_DoNotShareBatch()
    {
        var rig = new Rig();
        var a = rig.Enqueue(Key);
        var b = rig.Enqueue(Key with { Kind = "workflow:a/b:build.yml:main:1" });
        var c = rig.Enqueue(Key with { ConnectionId = Guid.NewGuid() });
        Assert.Equal(3, new[] { a.BatchId, b.BatchId, c.BatchId }.Distinct().Count());
        rig.Time.Advance(TimeSpan.FromSeconds(61));
        await Until(() => rig.SentCount == 3);
    }

    [Theory]
    [InlineData(StepRunErrorCategory.Authentication)]
    [InlineData(StepRunErrorCategory.ConfigurationError)]
    [InlineData(StepRunErrorCategory.Validation)]
    [InlineData(StepRunErrorCategory.RateLimiting)]
    [InlineData(StepRunErrorCategory.Timeout)]
    public async Task NonTransientFailure_IsSentOnce_ThenWarns(StepRunErrorCategory category)
    {
        var rig = new Rig();
        var attempts = 0;
        rig.Enqueue(send: (_, _) =>
        {
            Interlocked.Increment(ref attempts);
            throw new GitHubException(category, "x");
        });

        rig.Time.Advance(TimeSpan.FromSeconds(61));
        await Until(() => Volatile.Read(ref attempts) == 1);
        await rig.Dispatcher.WhenIdleAsync();
        rig.Time.Advance(TimeSpan.FromMinutes(2));
        await rig.Dispatcher.WhenIdleAsync();

        Assert.Equal(1, attempts);
        Assert.Contains(rig.Logger.Collector.GetSnapshot(), r => r.Level == Microsoft.Extensions.Logging.LogLevel.Warning && r.Message.Contains(category.ToString()));
    }

    [Fact]
    public async Task ServiceUnavailable_RetriesAt5And30Seconds_ThenWarns()
    {
        var rig = new Rig();
        var attempts = 0;
        rig.Enqueue(send: (_, _) =>
        {
            Interlocked.Increment(ref attempts);
            throw new GitHubException(StepRunErrorCategory.ServiceUnavailable, "x");
        });

        rig.Time.Advance(TimeSpan.FromSeconds(61));
        await Until(() => Volatile.Read(ref attempts) == 1);
        await Task.Delay(50);
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        await Until(() => Volatile.Read(ref attempts) == 2);
        await Task.Delay(50);
        rig.Time.Advance(TimeSpan.FromSeconds(30));
        await Until(() => Volatile.Read(ref attempts) == 3);
        await rig.Dispatcher.WhenIdleAsync();

        Assert.Equal(3, attempts);
        Assert.Contains(rig.Logger.Collector.GetSnapshot(), r => r.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
    }

    [Fact]
    public async Task Send_Throws_IsAFailure_WithoutLoggingTheMessage()
    {
        var rig = new Rig();
        rig.Enqueue(send: (_, _) => throw new InvalidOperationException("SECRET-MESSAGE-api.github.com/x"));
        rig.Time.Advance(TimeSpan.FromSeconds(61));
        await Until(() => rig.Logger.Collector.GetSnapshot().Any(r => r.Level == Microsoft.Extensions.Logging.LogLevel.Warning));
        Assert.DoesNotContain(rig.Logger.Collector.GetSnapshot(), r => r.Message.Contains("SECRET-MESSAGE") || r.Message.Contains("api.github.com"));
    }

    [Fact]
    public async Task StopAsync_FlushesPendingOnce()
    {
        var rig = new Rig();
        rig.Enqueue();
        rig.Enqueue();

        await rig.Dispatcher.StopAsync(CancellationToken.None);

        Assert.Equal(1, rig.SentCount);
    }

    [Fact]
    public void Dispatcher_HasNoStaticMutableFields()
    {
        var bad = typeof(CoalescingDispatcher).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => !f.IsLiteral && !(f.IsInitOnly && f.FieldType.IsValueType))
            .Where(f => !f.IsInitOnly)
            .ToList();
        Assert.Empty(bad);
    }
}

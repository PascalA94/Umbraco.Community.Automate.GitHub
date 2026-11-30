using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Client;

namespace Umbraco.Community.Automate.GitHub.Coalescing;

/// <summary>
/// Turns a burst of requests into one call (design 4.3): a trailing debounce with a ceiling, per connection and kind.
/// One singleton, also a hosted service so a clean shutdown flushes what is pending. All state is in instance fields
/// (pitfall P2): a static map would be shared by every site in the process and survive a reload.
/// </summary>
/// <remarks>
/// A batch is removed from the map before it is sent, so a request that arrives mid-send starts a new batch rather than
/// being added to one that has already left. Counts only are logged: paths and tags can carry names.
/// </remarks>
internal sealed class CoalescingDispatcher(TimeProvider time, ILogger<CoalescingDispatcher> logger)
    : IHostedService, IDisposable
{
    // Back-off before the second and third attempt (design 4.3).
    private readonly TimeSpan[] _retryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];
    private readonly ConcurrentDictionary<CoalesceKey, PendingBatch> _pending = new();
    private readonly ConcurrentDictionary<int, Task> _inFlight = new();
    private readonly CancellationTokenSource _stopRetrying = new();

    /// <summary>Adds the request to the key's batch, opening one if none is pending. The first request of a batch is not a join.</summary>
    public EnqueueResult Enqueue(
        CoalesceKey key,
        CoalesceSettings settings,
        Func<Guid, CancellationToken, Task> send)
    {
        while (true)
        {
            var batch = _pending.GetOrAdd(key, _ => new PendingBatch(key, Guid.NewGuid(), time.GetUtcNow()));
            lock (batch.Gate)
            {
                if (batch.Closed)
                {
                    // Fired between GetOrAdd and the lock; the map no longer holds it, so the next pass opens a new batch.
                    continue;
                }

                var joined = batch.Enqueues > 0;
                batch.Enqueues++;
                batch.Settings = settings;
                batch.Send = send;
                batch.LastAt = time.GetUtcNow();
                Arm(key, batch);
                return new EnqueueResult(batch.BatchId, joined);
            }
        }
    }

    /// <summary>Completes when every send now running or backing off has finished. For tests and shutdown.</summary>
    public Task WhenIdleAsync() => Task.WhenAll(_inFlight.Values);

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Sends every pending batch once, without retries, and waits for sends already running, within the host's shutdown token.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // A request that arrives after this starts a batch nobody will flush: the host is already stopping Automate.
        await _stopRetrying.CancelAsync();

        var flushes = new List<Task>();
        foreach (var (key, batch) in _pending.ToArray())
        {
            if (Close(key, batch))
            {
                flushes.Add(Track(RunAsync(batch, retry: false, cancellationToken)));
            }
        }

        try
        {
            await Task.WhenAll(flushes.Concat(_inFlight.Values)).WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Shutdown ended before every pending batch was sent.");
        }
    }

    public void Dispose()
    {
        _stopRetrying.Dispose();
        foreach (var batch in _pending.Values)
        {
            batch.Timer?.Dispose();
        }
    }

    // The caller holds batch.Gate.
    private void Arm(CoalesceKey key, PendingBatch batch)
    {
        var quiet = batch.LastAt + TimeSpan.FromSeconds(Math.Max(0, batch.Settings.CoalesceSeconds));
        var ceiling = batch.FirstAt + TimeSpan.FromSeconds(Math.Max(0, batch.Settings.MaxWaitSeconds));
        batch.FireAt = quiet < ceiling ? quiet : ceiling;

        var due = batch.FireAt - time.GetUtcNow();
        if (due < TimeSpan.Zero)
        {
            due = TimeSpan.Zero;
        }

        if (batch.Timer is null)
        {
            batch.Timer = time.CreateTimer(_ => OnTimer(key, batch), null, due, Timeout.InfiniteTimeSpan);
        }
        else
        {
            batch.Timer.Change(due, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnTimer(CoalesceKey key, PendingBatch batch)
    {
        lock (batch.Gate)
        {
            if (batch.Closed)
            {
                return;
            }

            // Either a callback queued before a request re-armed the timer, or the monotonic timer beat the wall
            // clock by a few ms (coarse timer ticks, an NTP step). Re-arm for the remainder: this one-shot timer
            // is the batch's only trigger, so dropping the callback would strand the batch until the next publish.
            var remaining = batch.FireAt - time.GetUtcNow();
            if (remaining > TimeSpan.Zero)
            {
                batch.Timer?.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }
        }

        if (Close(key, batch))
        {
            Track(RunAsync(batch, retry: true, CancellationToken.None));
        }
    }

    // Closes the batch and removes it from the map in one critical section, so it is sent exactly once and never joined afterwards.
    private bool Close(CoalesceKey key, PendingBatch batch)
    {
        lock (batch.Gate)
        {
            if (batch.Closed)
            {
                return false;
            }

            batch.Closed = true;
            batch.Timer?.Dispose();
            _pending.TryRemove(new KeyValuePair<CoalesceKey, PendingBatch>(key, batch));
            return true;
        }
    }

    private Task Track(Task task)
    {
        _inFlight[task.Id] = task;
        _ = task.ContinueWith(finished => _inFlight.TryRemove(finished.Id, out _), TaskScheduler.Default);
        return task;
    }

    private Task RunAsync(PendingBatch batch, bool retry, CancellationToken cancellationToken) =>
        Task.Run(() => SendWithRetriesAsync(batch, retry, cancellationToken), CancellationToken.None);

    private async Task SendWithRetriesAsync(PendingBatch batch, bool retry, CancellationToken cancellationToken)
    {
        var attempts = retry ? _retryDelays.Length + 1 : 1;
        StepRunErrorCategory category = StepRunErrorCategory.Unknown;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var failure = await TrySendAsync(batch, cancellationToken);
            if (failure is null)
            {
                logger.LogInformation("Batch {BatchId} sent after {Count} requests.", batch.BatchId, batch.Enqueues);
                return;
            }

            category = failure.Value;

            // Only a transient GitHub or network failure is retried. A dispatch is not idempotent, so a timeout (which may
            // have succeeded) is not retried, and a rate limit is not hammered: GitHub asks for at least a minute.
            if (attempt == attempts - 1 || category != StepRunErrorCategory.ServiceUnavailable)
            {
                break;
            }

            try
            {
                await Task.Delay(_retryDelays[attempt], time, _stopRetrying.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        // The steps already succeeded, so this is the only trace of a coalesced failure. Category only: no repository, workflow or token.
        logger.LogWarning("GitHub {Kind} batch {BatchId} failed: {Category}", batch.Key.Kind.Split(':')[0], batch.BatchId, category);
    }

    /// <summary>Returns null on success, otherwise the failure category. Never logs the exception message.</summary>
    private async Task<StepRunErrorCategory?> TrySendAsync(PendingBatch batch, CancellationToken cancellationToken)
    {
        try
        {
            await batch.Send(batch.BatchId, cancellationToken);
            return null;
        }
        catch (GitHubException ex)
        {
            return ex.Category;
        }
        catch (Exception)
        {
            return StepRunErrorCategory.Unknown;
        }
    }
}

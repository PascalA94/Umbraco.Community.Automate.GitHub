using Microsoft.Extensions.Logging;

namespace Umbraco.Community.Automate.GitHub.Webhooks;

/// <summary>
/// Rejects a GitHub delivery id already accepted for the same automation. GitHub signs no timestamp, so this is the
/// only replay defence: a captured request cannot be replayed while its id is remembered. It runs only after the
/// signature has passed, so unauthenticated traffic cannot fill it.
/// </summary>
/// <remarks>
/// Registered as a singleton: the lock below only makes check-and-add atomic if every request shares one guard.
/// State is per node; on a load-balanced site a replay to another node passes. It is the guard's own bounded
/// store, not the site's shared <c>IMemoryCache</c>, which could be compacted or size-limited elsewhere and
/// silently drop an entry, letting a replay through. Entries are pruned against the injected <see cref="TimeProvider"/>
/// (not the cache's own system clock) so expiry and tests follow one clock. Insertion order is expiry order because
/// the retention is constant, so pruning only ever looks at the front of the queue.
/// A manual "Redeliver" in GitHub reuses the original delivery id, so it is refused until <see cref="Retention"/> has
/// passed. That is deliberate: it is indistinguishable from a replay.
/// </remarks>
internal sealed class WebhookReplayGuard
{
    /// <summary>
    /// How long a delivery id is remembered. GitHub has no timestamp to bound a replay, so this bounds it instead:
    /// long enough to stop an immediate replay, short enough that a manual redelivery from GitHub's UI works the
    /// same hour.
    /// </summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(1);

    /// <summary>
    /// Entries kept at once. At the one-hour retention that is about 28 accepted deliveries a second, sustained;
    /// beyond it the guard refuses new deliveries (fail closed) and logs a warning.
    /// </summary>
    public const int DefaultMaxEntries = 100_000;

    private readonly object _gate = new();
    private readonly Dictionary<string, long> _seen = [];
    private readonly Queue<(string Key, long Start)> _order = new();
    private readonly TimeProvider _time;
    private readonly ILogger<WebhookReplayGuard> _logger;
    private readonly int _maxEntries;

    /// <summary>Creates the guard. <paramref name="maxEntries"/> is for tests; the site uses the default.</summary>
    public WebhookReplayGuard(TimeProvider time, ILogger<WebhookReplayGuard> logger, int maxEntries = DefaultMaxEntries)
    {
        _time = time;
        _logger = logger;
        _maxEntries = maxEntries;
    }

    /// <summary>
    /// Accepts the delivery id once per <paramref name="replayScope"/> while it is remembered.
    /// <paramref name="reason"/> says why it was refused, without request content.
    /// </summary>
    public bool TryAccept(string replayScope, Guid deliveryId, out string? reason)
    {
        var key = $"{replayScope}:{deliveryId:D}";

        // Two identical concurrent deliveries must not both pass, so the check and the add are one step.
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            Prune(now);

            if (_seen.ContainsKey(key))
            {
                reason = "This delivery was already accepted (replay).";
                return false;
            }

            // A full guard refuses rather than evicting: evicting an accepted id would let that delivery replay.
            if (_seen.Count >= _maxEntries)
            {
                _logger.LogWarning("GitHub webhook replay guard is full ({MaxEntries} entries); refusing deliveries until entries expire.", _maxEntries);
                reason = "The replay guard is at capacity.";
                return false;
            }

            _seen.Add(key, now);
            _order.Enqueue((key, now));
        }

        reason = null;
        return true;
    }

    private void Prune(long now)
    {
        while (_order.TryPeek(out var oldest) && _time.GetElapsedTime(oldest.Start, now) >= Retention)
        {
            _order.Dequeue();
            _seen.Remove(oldest.Key);
        }
    }
}

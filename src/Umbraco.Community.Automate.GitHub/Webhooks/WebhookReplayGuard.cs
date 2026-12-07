using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Umbraco.Community.Automate.GitHub.Webhooks;

/// <summary>
/// Rejects a signed body already accepted for the same automation. GitHub signs no timestamp, so this is the only
/// replay defence: a captured request cannot be replayed while its body hash is remembered. The key is the body, not
/// the <c>X-GitHub-Delivery</c> id, because that header is outside the HMAC: anyone holding one signed delivery could
/// resend it with a fresh id, whereas the signed body is the one thing a sender cannot change. It runs only after the
/// signature has passed, so unauthenticated traffic cannot fill it.
/// </summary>
/// <remarks>
/// Registered as a singleton: the lock below only makes check-and-add atomic if every request shares one guard.
/// State is per node; on a load-balanced site a replay to another node passes. It is the guard's own bounded
/// store, not the site's shared <c>IMemoryCache</c>, which could be compacted or size-limited elsewhere and
/// silently drop an entry, letting a replay through. Entries are pruned against the injected <see cref="TimeProvider"/>
/// (not the cache's own system clock) so expiry and tests follow one clock. Insertion order is expiry order because
/// the retention is constant, so pruning only ever looks at the front of the queue.
/// A manual "Redeliver" in GitHub resends the same body, so it is refused until <see cref="Retention"/> has passed.
/// That is deliberate: it is indistinguishable from a replay. For the same reason two deliveries with byte-identical
/// bodies inside the hour count as one, for example one event sent by two webhooks to the same address.
/// </remarks>
internal sealed class WebhookReplayGuard
{
    /// <summary>
    /// How long a body hash is remembered. GitHub has no timestamp to bound a replay, so this bounds it instead:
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
    /// Accepts the verified <paramref name="body"/> (the bytes the HMAC was checked over) once per
    /// <paramref name="replayScope"/> while its hash is remembered. <paramref name="reason"/> says why it was refused,
    /// without request content.
    /// </summary>
    public bool TryAccept(string replayScope, ReadOnlySpan<byte> body, out string? reason)
    {
        var key = $"{replayScope}:{Convert.ToHexStringLower(SHA256.HashData(body))}";

        // Two identical concurrent deliveries must not both pass, so the check and the add are one step.
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            Prune(now);

            if (_seen.ContainsKey(key))
            {
                reason = "This signed body was already accepted (replay).";
                return false;
            }

            // A full guard refuses rather than evicting: evicting an accepted entry would let that body replay.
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

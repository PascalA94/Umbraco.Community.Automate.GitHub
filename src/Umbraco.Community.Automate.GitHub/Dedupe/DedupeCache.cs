using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Umbraco.Community.Automate.GitHub.Configuration;

namespace Umbraco.Community.Automate.GitHub.Dedupe;

/// <summary>
/// Remembers the result of a create-issue or add-comment call for a short window, so a retried step with the same
/// dedupe key returns the existing result instead of posting twice (design C6). In memory and best effort: nothing is
/// persisted and nothing is written into the issue or comment, so a restart forgets it and two calls that overlap in
/// time can both pass. State is in instance fields (pitfall P2); the key is a caller-built string and no value is logged.
/// </summary>
internal sealed class DedupeCache(TimeProvider time, IOptions<GitHubOptions> options)
{
    /// <summary>A hard bound on the number of remembered keys, so a stream of distinct keys cannot grow memory without limit.</summary>
    public const int MaxEntries = 10_000;

    private readonly ConcurrentDictionary<string, (DateTimeOffset At, object Value)> _entries = new(StringComparer.Ordinal);

    public int Count => _entries.Count;

    public bool TryGet<T>(string key, out T value)
    {
        if (_entries.TryGetValue(key, out var entry) && time.GetUtcNow() - entry.At < Window && entry.Value is T typed)
        {
            value = typed;
            return true;
        }

        value = default!;
        return false;
    }

    public void Remember<T>(string key, T value)
    {
        Prune();
        _entries[key] = (time.GetUtcNow(), value!);
    }

    private TimeSpan Window => TimeSpan.FromMinutes(options.Value.DedupeWindowMinutes);

    private void Prune()
    {
        var now = time.GetUtcNow();
        foreach (var pair in _entries)
        {
            if (now - pair.Value.At >= Window)
            {
                _entries.TryRemove(pair.Key, out _);
            }
        }

        // Still full of live keys: drop the oldest, so the newest request is always remembered.
        while (_entries.Count >= MaxEntries)
        {
            var oldest = _entries.OrderBy(p => p.Value.At).FirstOrDefault();
            if (oldest.Key is null || !_entries.TryRemove(oldest.Key, out _))
            {
                break;
            }
        }
    }
}

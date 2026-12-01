using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Umbraco.Community.Automate.GitHub.Configuration;

namespace Umbraco.Community.Automate.GitHub.Dedupe;

/// <summary>
/// Remembers the result of a create-issue or add-comment call for a short window, so a retried step, or several steps
/// that run at once, with the same dedupe key post once and the rest return the existing result (design C6). The key is
/// reserved before the request goes out, so overlapping runs wait for the first one instead of all posting. In memory and
/// best effort: nothing is persisted and nothing is written into the issue or comment, so a restart forgets it. A call that
/// fails is forgotten at once, so a retry can post. State is in instance fields (pitfall P2); the caller passes a hash of
/// the key, so no key text is held or logged.
/// </summary>
internal sealed class DedupeCache(TimeProvider time, IOptions<GitHubOptions> options)
{
    /// <summary>A hard bound on the number of remembered keys, so a stream of distinct keys cannot grow memory without limit.</summary>
    public const int MaxEntries = 10_000;

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public int Count => _entries.Count;

    /// <summary>
    /// Builds the cache key: a SHA-256 of the kind, connection, credential, repository and the author's key, so no key text
    /// is held, and a different credential never shares an entry. Null when there is no usable key.
    /// </summary>
    public static string? KeyOf(string kind, Guid connectionId, string credential, RepositoryRef repo, string? scope, string? dedupeKey)
    {
        if (string.IsNullOrWhiteSpace(dedupeKey))
        {
            return null;
        }

        var text = $"{kind}|{connectionId}|{credential}|{repo.ToString().ToLowerInvariant()}|{scope}|{dedupeKey.Trim()}";
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// Runs <paramref name="run"/> unless the key is already reserved or remembered, in which case the earlier result is
    /// returned with <c>Duplicate</c> true. If the earlier call failed or was cancelled, this caller runs it instead.
    /// </summary>
    public async Task<(T Value, bool Duplicate)> RunOnceAsync<T>(string key, Func<Task<T>> run)
    {
        while (true)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var mine = new Entry(time.GetUtcNow(), completion.Task);
            Prune();
            var entry = _entries.GetOrAdd(key, mine);
            if (!ReferenceEquals(entry, mine))
            {
                if (entry.Task.IsCompleted && time.GetUtcNow() - entry.At >= Window)
                {
                    _entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
                    continue;
                }

                if (entry.Task is Task<T> earlier)
                {
                    try
                    {
                        return (await earlier, true);
                    }
                    catch (OperationCanceledException)
                    {
                        // The first call failed: it removed its reservation, so go round and try for ourselves.
                        continue;
                    }
                }
            }

            try
            {
                var value = await run();
                completion.SetResult(value);
                return (value, false);
            }
            catch
            {
                _entries.TryRemove(new KeyValuePair<string, Entry>(key, mine));

                // Cancelled rather than faulted, so a task nobody awaits never reports an unobserved exception.
                completion.SetCanceled();
                throw;
            }
        }
    }

    private TimeSpan Window => TimeSpan.FromMinutes(options.Value.DedupeWindowMinutes);

    private void Prune()
    {
        var now = time.GetUtcNow();
        foreach (var pair in _entries)
        {
            if (pair.Value.Task.IsCompleted && now - pair.Value.At >= Window)
            {
                _entries.TryRemove(pair);
            }
        }

        // Still full of live keys: drop the oldest finished one, so the newest request is always remembered.
        while (_entries.Count >= MaxEntries)
        {
            var oldest = _entries.Where(p => p.Value.Task.IsCompleted).OrderBy(p => p.Value.At).FirstOrDefault();
            if (oldest.Key is null || !_entries.TryRemove(oldest))
            {
                break;
            }
        }
    }

    private sealed record Entry(DateTimeOffset At, Task Task);
}

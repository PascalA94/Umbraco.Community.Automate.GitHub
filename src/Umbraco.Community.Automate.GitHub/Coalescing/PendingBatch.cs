namespace Umbraco.Community.Automate.GitHub.Coalescing;

/// <summary>Which connection and which call a batch belongs to. Identical dispatches (same repository, target and inputs) share a key; anything else batches separately.</summary>
internal sealed record CoalesceKey(Guid ConnectionId, string Kind);

/// <summary>A connection's window: wait <see cref="CoalesceSeconds"/> after the last request, but never longer than <see cref="MaxWaitSeconds"/> after the first.</summary>
internal sealed record CoalesceSettings(int CoalesceSeconds, int MaxWaitSeconds);

internal sealed record EnqueueResult(Guid BatchId, bool Joined);

/// <summary>
/// The requests collected for one key. All members are guarded by <see cref="Gate"/>; the dispatcher removes the batch
/// from its map in the same critical section that sets <see cref="Closed"/>, so a closed batch is never joined.
/// </summary>
internal sealed class PendingBatch(CoalesceKey key, Guid batchId, DateTimeOffset firstAt)
{
    public object Gate { get; } = new();

    public CoalesceKey Key { get; } = key;

    public Guid BatchId { get; } = batchId;

    public DateTimeOffset FirstAt { get; } = firstAt;

    public DateTimeOffset LastAt { get; set; } = firstAt;

    public DateTimeOffset FireAt { get; set; }

    public bool Closed { get; set; }

    public int Enqueues { get; set; }

    public ITimer? Timer { get; set; }

    public CoalesceSettings Settings { get; set; } = new(0, 0);

    /// <summary>Sends the dispatch. Throws a <see cref="GitHubException"/> on failure.</summary>
    public Func<Guid, CancellationToken, Task> Send { get; set; } = null!;
}

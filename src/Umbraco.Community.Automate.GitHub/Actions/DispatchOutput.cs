using System.ComponentModel;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>What <c>community.github.dispatchWorkflow</c> returns. Property names are permanent once released.</summary>
public sealed class DispatchOutput
{
    [Description("Sent (dispatched now), Queued (first request of a window) or Joined (added to a window already open). Queued and Joined mean the workflow is dispatched once when the connection's window closes.")]
    public string Status { get; set; } = string.Empty;

    [Description("The same value for every request that is merged into one dispatch. Not set when Status is Sent.")]
    public Guid? BatchId { get; set; }

    [Description("The workflow run id, when GitHub returns one. Only set when Status is Sent.")]
    public long? RunId { get; set; }

    [Description("The workflow run's page on github.com, when GitHub returns one. Only set when Status is Sent.")]
    public string? RunUrl { get; set; }
}

/// <summary>The three <c>Status</c> values the dispatch outputs use.</summary>
internal static class BatchStatus
{
    public const string Sent = "Sent";
    public const string Queued = "Queued";
    public const string Joined = "Joined";
}

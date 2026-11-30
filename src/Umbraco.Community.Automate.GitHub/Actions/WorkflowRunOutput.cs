using System.ComponentModel;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>What <c>community.github.getWorkflowRun</c> returns. Property names are permanent once released.</summary>
public sealed class WorkflowRunOutput
{
    [Description("queued, in_progress, completed, waiting, requested, pending, or unknown when GitHub returns a status this package does not know.")]
    public string Status { get; set; } = "unknown";

    [Description("success, failure, cancelled, skipped, timed_out, neutral, action_required, stale or startup_failure. Empty until the run has completed.")]
    public string? Conclusion { get; set; }

    [Description("True when Status is completed.")]
    public bool Completed { get; set; }

    [Description("The run's page on github.com.")]
    public string? Url { get; set; }
}

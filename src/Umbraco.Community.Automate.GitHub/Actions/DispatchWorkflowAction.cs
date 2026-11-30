using Microsoft.Extensions.DependencyInjection;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Coalescing;
using Umbraco.Community.Automate.GitHub.Connection;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>
/// Dispatches a GitHub Actions workflow: at once when the connection's window is 0, otherwise through the coalescing
/// dispatcher so a bulk publish gives one dispatch. The token is never sent, logged or returned.
/// </summary>
[Action(
    ActionAlias,
    "Dispatch GitHub workflow",
    Description = "Runs a GitHub Actions workflow that has a workflow_dispatch trigger, for example to rebuild a site after content is published. Identical requests in a window are merged into one dispatch.",
    Group = "GitHub",
    Icon = "icon-rocket",
    ConnectionTypeAlias = GitHubConnectionType.ConnectionAlias)]
public sealed class DispatchWorkflowAction : ActionBase<DispatchWorkflowSettings, DispatchOutput>
{
    /// <summary>The action alias. Frozen at first release.</summary>
    public const string ActionAlias = "community.github.dispatchWorkflow";

    private readonly IServiceScopeFactory _scopes;

    /// <summary>Services are resolved per run from a scope: the client and dispatcher are internal, so they can't be constructor parameters of a public type.</summary>
    public DispatchWorkflowAction(ActionInfrastructure infrastructure, IServiceScopeFactory scopes)
        : base(infrastructure) => _scopes = scopes;

    /// <inheritdoc />
    public override async Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
    {
        if (!ActionFailures.TryGetConnection<GitHubConnectionSettings>(context, out var connectionId, out var connection, out var failure))
        {
            return failure;
        }

        var settings = context.GetSettings<DispatchWorkflowSettings>() ?? new DispatchWorkflowSettings();
        if (!ActionFailures.TryGetRepository(settings.Repository, out var repo, out failure))
        {
            return failure;
        }

        using var scope = _scopes.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IGitHubClient>();
        var workflow = (settings.Workflow ?? string.Empty).Trim();
        var gitRef = (settings.Ref ?? string.Empty).Trim();
        var name = connection.CredentialName;

        try
        {
            var inputs = InputRules.ParseInputs(settings.Inputs);

            // Everything that can be checked without a request is checked now, so a bad credential, a repository that
            // is not allowed or a bad input fails here and not minutes later in a log nobody reads.
            client.Preflight(name, repo);
            InputRules.WorkflowDispatch(workflow, gitRef, inputs, scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Configuration.GitHubOptions>>().Value);

            var coalesceSeconds = Math.Clamp(connection.CoalesceSeconds, 0, 600);
            if (coalesceSeconds == 0)
            {
                var sent = await client.DispatchWorkflowAsync(name, repo, workflow, gitRef, inputs, cancellationToken);
                return Success(new DispatchOutput { Status = BatchStatus.Sent, BatchId = Guid.NewGuid(), RunId = sent.RunId, RunUrl = sent.RunUrl });
            }

            var settingsForWindow = new CoalesceSettings(coalesceSeconds, Math.Clamp(connection.MaxWaitSeconds, 1, 3600));
            var queued = scope.ServiceProvider.GetRequiredService<CoalescingDispatcher>().Enqueue(
                DispatchKey.ForWorkflow(connectionId.Value, repo, workflow, gitRef, inputs),
                settingsForWindow,
                (_, token) => client.DispatchWorkflowAsync(name, repo, workflow, gitRef, inputs, token));
            return Success(new DispatchOutput { Status = queued.Joined ? BatchStatus.Joined : BatchStatus.Queued, BatchId = queued.BatchId });
        }
        catch (GitHubException ex)
        {
            return ActionFailures.FromException(ex);
        }
    }
}

using Microsoft.Extensions.DependencyInjection;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Connection;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Reads a workflow run's state. Read-only; one request.</summary>
[Action(
    ActionAlias,
    "Get GitHub workflow run",
    Description = "Reads the status and conclusion of a GitHub Actions workflow run, for example the run a Dispatch GitHub workflow step started.",
    Group = "GitHub",
    Icon = "icon-search",
    ConnectionTypeAlias = GitHubConnectionType.ConnectionAlias)]
public sealed class GetWorkflowRunAction : ActionBase<GetWorkflowRunSettings, WorkflowRunOutput>
{
    /// <summary>The action alias. Frozen at first release.</summary>
    public const string ActionAlias = "community.github.getWorkflowRun";

    private readonly IServiceScopeFactory _scopes;

    /// <summary>Services are resolved per run from a scope: the client is internal.</summary>
    public GetWorkflowRunAction(ActionInfrastructure infrastructure, IServiceScopeFactory scopes)
        : base(infrastructure) => _scopes = scopes;

    /// <inheritdoc />
    public override async Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
    {
        if (!ActionFailures.TryGetConnection<GitHubConnectionSettings>(context, out _, out var connection, out var failure))
        {
            return failure;
        }

        var settings = context.GetSettings<GetWorkflowRunSettings>() ?? new GetWorkflowRunSettings();
        if (!ActionFailures.TryGetRepository(settings.Repository, out var repo, out failure))
        {
            return failure;
        }

        using var scope = _scopes.CreateScope();
        try
        {
            var runId = InputRules.PositiveNumber(settings.RunId, long.MaxValue, "The run id");
            var run = await scope.ServiceProvider.GetRequiredService<IGitHubClient>().GetWorkflowRunAsync(connection.CredentialName, repo, runId, cancellationToken);
            return Success(new WorkflowRunOutput { Status = run.Status, Conclusion = run.Conclusion, Completed = run.Status == "completed", Url = run.Url });
        }
        catch (GitHubException ex)
        {
            return ActionFailures.FromException(ex);
        }
    }
}

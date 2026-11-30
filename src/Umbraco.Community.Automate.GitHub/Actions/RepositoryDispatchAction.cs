using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Coalescing;
using Umbraco.Community.Automate.GitHub.Configuration;
using Umbraco.Community.Automate.GitHub.Connection;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>
/// Sends a <c>repository_dispatch</c> event to a repository: at once when the connection's window is 0, otherwise through
/// the coalescing dispatcher so identical events in a window are sent once.
/// </summary>
[Action(
    ActionAlias,
    "Send GitHub repository dispatch",
    Description = "Sends a repository_dispatch event that starts workflows listening for it. Identical events in a window are merged into one.",
    Group = "GitHub",
    Icon = "icon-rocket",
    ConnectionTypeAlias = GitHubConnectionType.ConnectionAlias)]
public sealed class RepositoryDispatchAction : ActionBase<RepositoryDispatchSettings, RepositoryDispatchOutput>
{
    /// <summary>The action alias. Frozen at first release.</summary>
    public const string ActionAlias = "community.github.repositoryDispatch";

    private readonly IServiceScopeFactory _scopes;

    /// <summary>Services are resolved per run from a scope: the client and dispatcher are internal.</summary>
    public RepositoryDispatchAction(ActionInfrastructure infrastructure, IServiceScopeFactory scopes)
        : base(infrastructure) => _scopes = scopes;

    /// <inheritdoc />
    public override async Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
    {
        if (!ActionFailures.TryGetConnection<GitHubConnectionSettings>(context, out var connectionId, out var connection, out var failure))
        {
            return failure;
        }

        var settings = context.GetSettings<RepositoryDispatchSettings>() ?? new RepositoryDispatchSettings();
        if (!ActionFailures.TryGetRepository(settings.Repository, out var repo, out failure))
        {
            return failure;
        }

        using var scope = _scopes.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IGitHubClient>();
        var eventType = (settings.EventType ?? string.Empty).Trim();
        var payload = string.IsNullOrWhiteSpace(settings.ClientPayload) ? "{}" : settings.ClientPayload;
        var name = connection.CredentialName;

        try
        {
            client.Preflight(name, repo);
            using (InputRules.RepositoryDispatch(eventType, payload, scope.ServiceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value))
            {
            }

            var coalesceSeconds = Math.Clamp(connection.CoalesceSeconds, 0, 600);
            if (coalesceSeconds == 0)
            {
                await client.RepositoryDispatchAsync(name, repo, eventType, payload, cancellationToken);
                return Success(new RepositoryDispatchOutput { Status = BatchStatus.Sent, BatchId = Guid.NewGuid() });
            }

            var settingsForWindow = new CoalesceSettings(coalesceSeconds, Math.Clamp(connection.MaxWaitSeconds, 1, 3600));
            var queued = scope.ServiceProvider.GetRequiredService<CoalescingDispatcher>().Enqueue(
                DispatchKey.ForRepositoryDispatch(connectionId.Value, repo, eventType, payload),
                settingsForWindow,
                (_, token) => client.RepositoryDispatchAsync(name, repo, eventType, payload, token));
            return Success(new RepositoryDispatchOutput { Status = queued.Joined ? BatchStatus.Joined : BatchStatus.Queued, BatchId = queued.BatchId });
        }
        catch (GitHubException ex)
        {
            return ActionFailures.FromException(ex);
        }
    }
}

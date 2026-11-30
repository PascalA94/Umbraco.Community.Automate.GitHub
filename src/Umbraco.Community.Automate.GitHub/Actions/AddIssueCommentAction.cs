using Microsoft.Extensions.DependencyInjection;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Connection;
using Umbraco.Community.Automate.GitHub.Dedupe;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Adds a comment to an issue or pull request. An optional dedupe key stops a retried step posting twice (design C6).</summary>
[Action(
    ActionAlias,
    "Add GitHub issue comment",
    Description = "Comments on an issue or pull request in an allowed repository. An optional dedupe key stops a retried step posting the comment twice.",
    Group = "GitHub",
    Icon = "icon-chat",
    ConnectionTypeAlias = GitHubConnectionType.ConnectionAlias)]
public sealed class AddIssueCommentAction : ActionBase<AddIssueCommentSettings, CommentOutput>
{
    /// <summary>The action alias. Frozen at first release.</summary>
    public const string ActionAlias = "community.github.addIssueComment";

    private readonly IServiceScopeFactory _scopes;

    /// <summary>Services are resolved per run from a scope: the client and cache are internal.</summary>
    public AddIssueCommentAction(ActionInfrastructure infrastructure, IServiceScopeFactory scopes)
        : base(infrastructure) => _scopes = scopes;

    /// <inheritdoc />
    public override async Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
    {
        if (!ActionFailures.TryGetConnection<GitHubConnectionSettings>(context, out var connectionId, out var connection, out var failure))
        {
            return failure;
        }

        var settings = context.GetSettings<AddIssueCommentSettings>() ?? new AddIssueCommentSettings();
        if (!ActionFailures.TryGetRepository(settings.Repository, out var repo, out failure))
        {
            return failure;
        }

        using var scope = _scopes.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IGitHubClient>();
        var cache = scope.ServiceProvider.GetRequiredService<DedupeCache>();
        var key = string.IsNullOrWhiteSpace(settings.DedupeKey) ? null : $"comment|{connectionId}|{repo.ToString().ToLowerInvariant()}|{settings.IssueNumber}|{settings.DedupeKey.Trim()}";

        if (key is not null && cache.TryGet<CommentResult>(key, out var existing))
        {
            context.LogInfo("A dedupe key matched a recent comment, so none was posted.");
            return Success(new CommentOutput { CommentId = existing.Id, Url = existing.Url, Duplicate = true });
        }

        try
        {
            var posted = await client.AddCommentAsync(connection.CredentialName, repo, settings.IssueNumber, settings.Body ?? string.Empty, cancellationToken);
            if (key is not null)
            {
                cache.Remember(key, posted);
            }

            return Success(new CommentOutput { CommentId = posted.Id, Url = posted.Url });
        }
        catch (GitHubException ex)
        {
            return ActionFailures.FromException(ex);
        }
    }
}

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
        try
        {
            var issueNumber = (int)InputRules.PositiveNumber(settings.IssueNumber, int.MaxValue, "The issue number");
            var key = DedupeCache.KeyOf("comment", connectionId.Value, connection.CredentialName, repo, issueNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), settings.DedupeKey);
            if (key is null && settings.DedupeKey is not null)
            {
                context.LogInfo("The dedupe key is empty, so duplicates are not suppressed.");
            }

            // Before any cache lookup: a remembered key must not skip the credential or allow-list check.
            client.Preflight(connection.CredentialName, repo);
            Task<CommentResult> Post() => client.AddCommentAsync(connection.CredentialName, repo, issueNumber, settings.Body ?? string.Empty, cancellationToken);

            if (key is null)
            {
                var posted = await Post();
                return Success(new CommentOutput { CommentId = posted.Id, Url = posted.Url });
            }

            var (result, duplicate) = await scope.ServiceProvider.GetRequiredService<DedupeCache>().RunOnceAsync(key, Post);
            if (duplicate)
            {
                context.LogInfo("A dedupe key matched a recent comment, so none was posted.");
            }

            return Success(new CommentOutput { CommentId = result.Id, Url = result.Url, Duplicate = duplicate });
        }
        catch (GitHubException ex)
        {
            return ActionFailures.FromException(ex);
        }
    }
}

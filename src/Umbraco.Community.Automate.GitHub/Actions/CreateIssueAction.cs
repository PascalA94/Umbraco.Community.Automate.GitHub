using Microsoft.Extensions.DependencyInjection;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Connection;
using Umbraco.Community.Automate.GitHub.Dedupe;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Creates a GitHub issue. An optional dedupe key stops a retried step creating a second one (design C6).</summary>
[Action(
    ActionAlias,
    "Create GitHub issue",
    Description = "Opens an issue in an allowed repository, for example when a page is unpublished or a form arrives. An optional dedupe key stops a retried step creating a second issue.",
    Group = "GitHub",
    Icon = "icon-bug",
    ConnectionTypeAlias = GitHubConnectionType.ConnectionAlias)]
public sealed class CreateIssueAction : ActionBase<CreateIssueSettings, IssueOutput>
{
    /// <summary>The action alias. Frozen at first release.</summary>
    public const string ActionAlias = "community.github.createIssue";

    private readonly IServiceScopeFactory _scopes;

    /// <summary>Services are resolved per run from a scope: the client and cache are internal.</summary>
    public CreateIssueAction(ActionInfrastructure infrastructure, IServiceScopeFactory scopes)
        : base(infrastructure) => _scopes = scopes;

    /// <inheritdoc />
    public override async Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
    {
        if (!ActionFailures.TryGetConnection<GitHubConnectionSettings>(context, out var connectionId, out var connection, out var failure))
        {
            return failure;
        }

        var settings = context.GetSettings<CreateIssueSettings>() ?? new CreateIssueSettings();
        if (!ActionFailures.TryGetRepository(settings.Repository, out var repo, out failure))
        {
            return failure;
        }

        using var scope = _scopes.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IGitHubClient>();
        var key = DedupeCache.KeyOf("issue", connectionId.Value, connection.CredentialName, repo, null, settings.DedupeKey);
        if (key is null && settings.DedupeKey is not null)
        {
            context.LogInfo("The dedupe key is empty, so duplicates are not suppressed.");
        }

        try
        {
            // Before any cache lookup: a remembered key must not skip the credential or allow-list check.
            client.Preflight(connection.CredentialName, repo);
            Task<IssueResult> Create() => client.CreateIssueAsync(
                connection.CredentialName,
                repo,
                settings.Title ?? string.Empty,
                settings.Body,
                SplitList(settings.Labels),
                SplitList(settings.Assignees),
                cancellationToken);

            if (key is null)
            {
                var created = await Create();
                return Success(new IssueOutput { Number = created.Number, Url = created.Url });
            }

            var (result, duplicate) = await scope.ServiceProvider.GetRequiredService<DedupeCache>().RunOnceAsync(key, Create);
            if (duplicate)
            {
                context.LogInfo("A dedupe key matched a recent issue, so none was created.");
            }

            return Success(new IssueOutput { Number = result.Number, Url = result.Url, Duplicate = duplicate });
        }
        catch (GitHubException ex)
        {
            return ActionFailures.FromException(ex);
        }
    }

    private static List<string> SplitList(string? text) =>
        (text ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
}

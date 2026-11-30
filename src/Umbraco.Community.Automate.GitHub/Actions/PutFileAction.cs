using Microsoft.Extensions.DependencyInjection;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Connection;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>
/// Commits a file to an allowed repository. Create-only unless the step turns Overwrite on; never force-pushes; writes only
/// to the branch named in the step. Content leaves Umbraco for a repository, so the README says to use a private one.
/// </summary>
[Action(
    ActionAlias,
    "Create or update GitHub file",
    Description = "Commits a file to a branch of an allowed repository, for example to keep a published page as JSON or markdown in Git. Create-only unless Overwrite is on.",
    Group = "GitHub",
    Icon = "icon-document",
    ConnectionTypeAlias = GitHubConnectionType.ConnectionAlias)]
public sealed class PutFileAction : ActionBase<PutFileSettings, PutFileOutput>
{
    /// <summary>The action alias. Frozen at first release.</summary>
    public const string ActionAlias = "community.github.putFile";

    private readonly IServiceScopeFactory _scopes;

    /// <summary>Services are resolved per run from a scope: the client is internal.</summary>
    public PutFileAction(ActionInfrastructure infrastructure, IServiceScopeFactory scopes)
        : base(infrastructure) => _scopes = scopes;

    /// <inheritdoc />
    public override async Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
    {
        if (!ActionFailures.TryGetConnection<GitHubConnectionSettings>(context, out _, out var connection, out var failure))
        {
            return failure;
        }

        var settings = context.GetSettings<PutFileSettings>() ?? new PutFileSettings();
        if (!ActionFailures.TryGetRepository(settings.Repository, out var repo, out failure))
        {
            return failure;
        }

        using var scope = _scopes.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IGitHubClient>();

        // Only the path and size are logged: the content may be private.
        context.LogInfo($"Writing {(settings.Content ?? string.Empty).Length} characters ({(settings.Overwrite ? "overwrite allowed" : "create only")}).");
        try
        {
            var result = await client.PutFileAsync(
                connection.CredentialName,
                repo,
                (settings.Path ?? string.Empty).Trim(),
                (settings.Branch ?? string.Empty).Trim(),
                settings.Content ?? string.Empty,
                settings.CommitMessage ?? string.Empty,
                settings.Overwrite,
                cancellationToken);
            return Success(new PutFileOutput { CommitSha = result.CommitSha, FileUrl = result.FileUrl });
        }
        catch (GitHubException ex)
        {
            return ActionFailures.FromException(ex);
        }
    }
}

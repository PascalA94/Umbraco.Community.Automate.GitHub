using Microsoft.Extensions.DependencyInjection;
using Umbraco.Automate.Core.Actions;
using Umbraco.Automate.Core.Connections;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Credentials;

namespace Umbraco.Community.Automate.GitHub.Connection;

/// <summary>
/// The <c>community.github.token</c> connection. Test connection reads the credential and then one allowed repository
/// from GitHub; it never changes anything there.
/// </summary>
[ConnectionType(
    ConnectionAlias,
    "GitHub (fine-grained token)",
    Description = "Acts on GitHub with a fine-grained personal access token. The token and the allowed repositories are kept in configuration, never on the connection.",
    Group = "GitHub",
    Icon = "icon-code")]
public sealed class GitHubConnectionType : ConnectionTypeBase<GitHubConnectionSettings>
{
    /// <summary>The connection alias. Frozen at first release.</summary>
    public const string ConnectionAlias = "community.github.token";

    private readonly IServiceScopeFactory _scopes;

    /// <summary>
    /// Automate builds the type through DI with a public constructor, and the client and store are internal, so
    /// services are resolved per validation from a scope; nothing is resolved or fetched at construction.
    /// </summary>
    public GitHubConnectionType(ConnectionTypeInfrastructure infrastructure, IServiceScopeFactory scopes)
        : base(infrastructure)
    {
        _scopes = scopes;
    }

    /// <inheritdoc />
    public override async Task<ConnectionValidationResult> ValidateAsync(object? settings, CancellationToken cancellationToken)
    {
        if (settings is not GitHubConnectionSettings typed)
        {
            return ConnectionValidationResult.Failure("Enter the credential name.");
        }

        using var scope = _scopes.CreateScope();
        int allowed;
        try
        {
            allowed = await scope.ServiceProvider.GetRequiredService<IGitHubClient>().CheckConnectionAsync(typed.CredentialName, cancellationToken);
        }
        catch (GitHubException ex)
        {
            return ConnectionValidationResult.Failure(ex.Message);
        }

        var message = $"The token works and can read the first of {allowed} allowed {(allowed == 1 ? "repository" : "repositories")}. Nothing was changed on GitHub.";
        var sourceCheck = scope.ServiceProvider.GetRequiredService<GitHubCredentialSourceCheck>();
        if (sourceCheck.FindCommittedFile(typed.CredentialName, GitHubCredentialPart.Token) is { } file)
        {
            message += $" Warning: the token is read from {file}. Move it to user secrets, environment variables, Umbraco Cloud secrets or Key Vault.";
        }

        return ConnectionValidationResult.Success(message);
    }
}

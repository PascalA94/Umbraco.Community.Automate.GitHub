namespace Umbraco.Community.Automate.GitHub.Credentials;

/// <summary>
/// The credential values the package reads from configuration for one credential name.
/// </summary>
// Public only because the contract test classes must be public for xUnit v2 and name this enum as a type argument.
public enum GitHubCredentialPart
{
    /// <summary>The fine-grained personal access token used as the bearer credential.</summary>
    Token,

    /// <summary>The comma-separated <c>owner/name</c> list of repositories this credential may act on.</summary>
    AllowedRepositories,

    /// <summary>The secret GitHub signs webhook deliveries with (used from the webhook milestone).</summary>
    WebhookSecret,
}

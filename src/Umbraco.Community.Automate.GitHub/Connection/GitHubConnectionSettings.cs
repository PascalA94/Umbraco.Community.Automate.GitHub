using Umbraco.Automate.Core.Settings;

namespace Umbraco.Community.Automate.GitHub.Connection;

/// <summary>
/// Settings for the <c>community.github.token</c> connection. Nothing here is a secret: the token and the list of
/// repositories it may act on live in configuration, and only the client reads them, so a backoffice admin can't send
/// the token anywhere or widen the list. Property names are permanent once released.
/// </summary>
public sealed class GitHubConnectionSettings
{
    /// <summary>The name of a package-owned credential in configuration (not the token).</summary>
    [Field(
        Label = "Credential name",
        Description = "The name of the credential configured under Umbraco:Automate:GitHub:Credentials. This is a name, not the token.",
        SupportsBindings = false,
        IsSensitive = false,
        SortOrder = 1)]
    public string CredentialName { get; set; } = string.Empty;

    /// <summary>How long after the last dispatch request the workflow is dispatched, in seconds. 0 (the default) dispatches at once.</summary>
    [Field(
        Label = "Coalesce seconds",
        Description = "For the two dispatch actions only. 0 (the default) dispatches every request at once and returns the run id. Above 0, wait this long after the last identical request, so a bulk publish dispatches once: only requests with exactly the same inputs merge, there is no run id, and a failure after the step has finished appears only in the application log. 0 to 600.",
        SupportsBindings = false,
        SortOrder = 2)]
    public int CoalesceSeconds { get; set; }

    /// <summary>The longest a burst can delay a dispatch, in seconds.</summary>
    [Field(
        Label = "Maximum wait seconds",
        Description = "A steady stream of identical requests still dispatches at least this often.",
        SupportsBindings = false,
        SortOrder = 3)]
    public int MaxWaitSeconds { get; set; } = 300;
}

using System.Diagnostics.CodeAnalysis;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Client;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>The failure results every action returns, so categories and texts match everywhere.</summary>
internal static class ActionFailures
{
    /// <summary>A call failed: keep its category and its fixed message. The exception has no inner exception.</summary>
    public static ActionResult FromException(GitHubException exception) => ActionResult.Failed(exception, exception.Category);

    public static ActionResult Validation(string message) =>
        ActionResult.Failed(new GitHubException(StepRunErrorCategory.Validation, message), StepRunErrorCategory.Validation);

    public static ActionResult Configuration(string message) =>
        ActionResult.Failed(new GitHubException(StepRunErrorCategory.ConfigurationError, message), StepRunErrorCategory.ConfigurationError);

    /// <summary>Reads the step's connection settings, or fails with a fixed message that never echoes a value.</summary>
    public static bool TryGetConnection<T>(ActionContext context, [NotNullWhen(true)] out Guid? connectionId, [NotNullWhen(true)] out T? settings, [NotNullWhen(false)] out ActionResult? failure)
        where T : class, new()
    {
        connectionId = null;
        settings = null;
        failure = null;
        if (context.Connection is not { } connection)
        {
            failure = Configuration("This step needs a GitHub connection.");
            return false;
        }

        settings = connection.GetSettings<T>();
        if (settings is null)
        {
            failure = Configuration("The connection settings could not be read.");
            return false;
        }

        connectionId = connection.Id;
        return true;
    }

    /// <summary>Parses the step's repository field or fails with a fixed message.</summary>
    public static bool TryGetRepository(string? value, out RepositoryRef repo, [NotNullWhen(false)] out ActionResult? failure)
    {
        failure = null;
        if (RepositoryRef.TryParse(value?.Trim(), out repo))
        {
            return true;
        }

        failure = Validation("The repository must be written as owner/name.");
        return false;
    }
}

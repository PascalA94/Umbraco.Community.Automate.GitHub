using System.Net;
using Umbraco.Automate.Core.Actions;

namespace Umbraco.Community.Automate.GitHub.Client;

/// <summary>Maps a GitHub failure to an Automate error category and a fixed text. Nothing from the answer is ever echoed.</summary>
internal static class GitHubErrors
{
    public static readonly (StepRunErrorCategory Category, string Message) Unreachable =
        (StepRunErrorCategory.ServiceUnavailable, "Couldn't reach GitHub.");

    public static (StepRunErrorCategory Category, string Message) TimedOut(int seconds) =>
        (StepRunErrorCategory.Timeout, $"GitHub didn't answer within {seconds} seconds.");

    public static (StepRunErrorCategory Category, string Message) Classify(GitHubResponse response)
    {
        var number = (int)response.Status;
        if (IsRateLimited(response))
        {
            var wait = response.RetryAfterSeconds is { } seconds and > 0 ? $" Try again in {seconds} seconds." : string.Empty;
            return (StepRunErrorCategory.RateLimiting, "GitHub is rate limiting this token." + wait);
        }

        return number switch
        {
            < 300 => (StepRunErrorCategory.InvalidResponse, $"GitHub answered unexpectedly ({number})."),
            < 400 => (StepRunErrorCategory.InvalidResponse, "GitHub answered with a redirect, which this package never follows."),
            401 => (StepRunErrorCategory.Authentication, "GitHub refused the token. Check that it is valid and has not expired."),
            403 => (StepRunErrorCategory.Authentication, "The token does not have permission for this action."),
            404 => (StepRunErrorCategory.ConfigurationError, "GitHub could not find the repository, workflow or item, or the token cannot see it."),
            409 => (StepRunErrorCategory.Validation, "GitHub reported a conflict with the current state. Try again."),
            410 => (StepRunErrorCategory.ConfigurationError, "That GitHub feature is not available for the repository (for example issues are turned off)."),
            422 => (StepRunErrorCategory.Validation, "GitHub rejected the request as invalid."),
            >= 500 => (StepRunErrorCategory.ServiceUnavailable, $"GitHub returned {number}."),
            _ => (StepRunErrorCategory.InvalidResponse, $"GitHub rejected the request ({number})."),
        };
    }

    /// <summary>429, or a 403 that GitHub marks as a primary or secondary limit (remaining 0, a Retry-After, or its wording).</summary>
    private static bool IsRateLimited(GitHubResponse response) =>
        response.Status == HttpStatusCode.TooManyRequests
        || (response.Status == HttpStatusCode.Forbidden
            && (response.RateLimitExhausted
                || response.RetryAfterSeconds is not null
                || response.Body.Contains("rate limit", StringComparison.OrdinalIgnoreCase)));
}

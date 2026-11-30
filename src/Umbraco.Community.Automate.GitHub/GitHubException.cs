using Umbraco.Automate.Core.Actions;

namespace Umbraco.Community.Automate.GitHub;

/// <summary>
/// The only exception the package's client and guards throw. It carries an Automate error category and a fixed message,
/// and never an <see cref="Exception.InnerException"/>: an <c>HttpRequestException</c> message or request URI could hold
/// a repository path or a header value.
/// </summary>
internal sealed class GitHubException(StepRunErrorCategory category, string message) : Exception(message)
{
    public StepRunErrorCategory Category { get; } = category;
}

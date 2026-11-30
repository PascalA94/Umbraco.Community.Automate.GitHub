namespace Umbraco.Community.Automate.GitHub.Client;

/// <summary>The answer to a workflow dispatch. Both members are null when GitHub returned no run details.</summary>
internal sealed record DispatchResult(long? RunId, string? RunUrl);

internal sealed record IssueResult(int Number, string? Url);

internal sealed record CommentResult(long Id, string? Url);

internal sealed record FileResult(string? CommitSha, string? FileUrl);

/// <summary>A workflow run's state. <see cref="Status"/> and <see cref="Conclusion"/> only ever hold GitHub's known words.</summary>
internal sealed record RunResult(string Status, string? Conclusion, string? Url);

namespace Umbraco.Community.Automate.GitHub.Client;

/// <summary>
/// Every call to GitHub goes through here. Each method resolves the credential, checks the repository against the
/// credential's allow-list, validates its inputs, and only then makes a request. A failure is a
/// <see cref="GitHubException"/> with a fixed message and a null inner exception; only caller cancellation escapes as
/// an <see cref="OperationCanceledException"/>.
/// </summary>
internal interface IGitHubClient
{
    Task<DispatchResult> DispatchWorkflowAsync(string credentialName, RepositoryRef repo, string workflow, string gitRef, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken);

    Task RepositoryDispatchAsync(string credentialName, RepositoryRef repo, string eventType, string clientPayloadJson, CancellationToken cancellationToken);

    Task<IssueResult> CreateIssueAsync(string credentialName, RepositoryRef repo, string title, string? body, IReadOnlyList<string> labels, IReadOnlyList<string> assignees, CancellationToken cancellationToken);

    Task<CommentResult> AddCommentAsync(string credentialName, RepositoryRef repo, int issueNumber, string body, CancellationToken cancellationToken);

    /// <summary>Creates a file, or with <paramref name="overwrite"/> replaces it. Without overwrite an existing file is a validation failure.</summary>
    Task<FileResult> PutFileAsync(string credentialName, RepositoryRef repo, string path, string branch, string content, string commitMessage, bool overwrite, CancellationToken cancellationToken);

    Task<RunResult> GetWorkflowRunAsync(string credentialName, RepositoryRef repo, long runId, CancellationToken cancellationToken);

    /// <summary>Reads the credential and checks the repository against its allow-list, with no request. Lets a coalesced dispatch fail in the step.</summary>
    void Preflight(string credentialName, RepositoryRef repo);

    /// <summary>
    /// Test connection: reads the credential, then reads the first allowed repository from GitHub to prove the token and
    /// the entry work. Returns how many repositories the credential allows. Never changes anything on GitHub.
    /// </summary>
    Task<int> CheckConnectionAsync(string credentialName, CancellationToken cancellationToken);
}

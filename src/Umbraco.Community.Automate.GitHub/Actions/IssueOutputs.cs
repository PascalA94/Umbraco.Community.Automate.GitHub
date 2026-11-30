using System.ComponentModel;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>What <c>community.github.createIssue</c> returns. Property names are permanent once released.</summary>
public sealed class IssueOutput
{
    [Description("The issue number.")]
    public int Number { get; set; }

    [Description("The issue's page on github.com.")]
    public string? Url { get; set; }

    [Description("True when the same dedupe key was used within the window, so the existing issue is returned and nothing was created.")]
    public bool Duplicate { get; set; }
}

/// <summary>What <c>community.github.addIssueComment</c> returns. Property names are permanent once released.</summary>
public sealed class CommentOutput
{
    [Description("The comment id.")]
    public long CommentId { get; set; }

    [Description("The comment's page on github.com.")]
    public string? Url { get; set; }

    [Description("True when the same dedupe key was used within the window, so the existing comment is returned and nothing was posted.")]
    public bool Duplicate { get; set; }
}

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// A pull request to open.
/// </summary>
/// <param name="Repository">The address of the repository.</param>
/// <param name="Base">The branch to merge into.</param>
/// <param name="Head">The branch with the changes.</param>
/// <param name="Title">The title, which GitHub offers as the message of a squashed commit.</param>
/// <param name="Body">The description in Markdown.</param>
public sealed record PullRequest(string Repository, string Base, string Head, string Title, string Body);

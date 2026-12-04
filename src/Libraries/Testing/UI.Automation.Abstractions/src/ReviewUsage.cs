namespace _42.Testing.UI.Automation;

// The tokens a review took, as the model's API counts them.
public sealed record ReviewUsage(long InputTokens, long OutputTokens, long CacheReadInputTokens = 0, long CacheCreationInputTokens = 0);

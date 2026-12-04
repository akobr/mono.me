namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// The reviewer and model, and the tokens of its calls for this test.
public sealed record ReviewerRecord(string Name, string Model, long? InputTokens = null, long? OutputTokens = null, long? CacheReadInputTokens = null, long? CacheCreationInputTokens = null);

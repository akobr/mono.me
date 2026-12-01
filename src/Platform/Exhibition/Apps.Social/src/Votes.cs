namespace _42.Platform.Exhibition.Apps.Social;

// The votes of the session in the channel's poll. A session has one vote, so the two counts add up to one at most,
// and Mine is the option that has it: a, b, or null before the first vote.
public sealed record Votes(int A, int B, string? Mine);

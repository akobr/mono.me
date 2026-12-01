namespace _42.Platform.Exhibition.Apps.Social;

// A vote that counted. Previous is the option that the session voted for before, absent with a first vote.
public sealed record PollVoteResult(string Option, string? Previous, string? Question, string Message);

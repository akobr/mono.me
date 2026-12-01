namespace _42.Platform.Exhibition.Apps.Social;

// One of the canned messages as GET /api/app offers it: the id that a visitor posts, the text as it is written, and
// whether it is the rude one. The text is the application's own line and nothing a visitor typed, so it is not masked
// here: the filter of a channel works on it when it is posted.
public sealed record MessageChoice(string Id, string Text, bool Rude);

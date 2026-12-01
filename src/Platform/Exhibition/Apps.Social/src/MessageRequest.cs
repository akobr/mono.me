namespace _42.Platform.Exhibition.Apps.Social;

// The input of POST /api/tenants/{key}/messages: the id of one of the canned messages.
public sealed record MessageRequest(string? Message);

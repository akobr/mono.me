namespace _42.Platform.Exhibition.Apps.Crm;

// A new ticket: its number, and what the tenant's configuration decided for it. The queue, the person it escalates
// to, the minutes to respond and the automatic reply are absent where the tenant has none.
public sealed record TicketResult(
    string Number,
    string Category,
    string Priority,
    string? Queue,
    string? EscalateTo,
    int? RespondWithinMinutes,
    string? AutoReply);

namespace _42.Platform.Exhibition.Apps.Crm;

// How a tenant's desk makes and routes its tickets. The categories are what a ticket can be about: the ticket
// categories of BoomDesk, the stages of a candidate in LairForce CRM. The priority is "normal" where the document
// says none.
public sealed record TicketSettings(
    string? Prefix,
    string? NumberFormat,
    IReadOnlyList<string> Categories,
    string? Queue,
    string? EscalateTo,
    string Priority,
    int? AutoCloseAfterMinutes,
    string? AutoReply,
    string? Digest);

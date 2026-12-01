namespace _42.Platform.Exhibition.Apps.Crm;

// The input of POST /api/tenants/{key}/tickets: one of tickets.categories of the tenant's settings.
public sealed record TicketRequest(string? Category);

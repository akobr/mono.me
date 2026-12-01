namespace _42.Platform.Exhibition.Apps.Crm;

// What the CRM makes of a tenant's configuration. BoomDesk has customers; LairForce CRM has a ransom and threats. The
// part that a tenant's Application does not have is null, and absent in the answer.
public sealed record CrmSettings(
    TicketSettings Tickets,
    CustomerSettings? Customers,
    RansomSettings? Ransom,
    ThreatSettings? Threats,
    int? Seats);

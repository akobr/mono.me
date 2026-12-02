using System.Text.Json.Serialization;

namespace _42.Platform.Exhibition.Apps.Crm;

// What a visitor did in a tenant: the last ten tickets, the oldest first. Created counts every ticket of the session
// in the tenant, also the ones that are no longer kept, so the numbers go on. It is not answered.
public sealed record CrmState(IReadOnlyList<Ticket> Tickets, [property: JsonIgnore] int Created);

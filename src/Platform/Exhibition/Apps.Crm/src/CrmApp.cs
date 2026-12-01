using _42.Platform.Exhibition.Apps.Shared;

namespace _42.Platform.Exhibition.Apps.Crm;

// The CRM of Fourth Wall Software: BoomDesk for Acme Corp and LairForce CRM for Globex, one tenant per AppUsage of
// rst.crm. A tenant's desk makes tickets as its configuration says: the number, the priority, the queue and the reply.
public sealed class CrmApp : ExhibitionApp<CrmSettings, CrmState>
{
    public const string TicketsAction = "tickets";
    public const string TectonicDisruptionAction = "tectonic-disruption";

    // How many tickets of a session a tenant keeps.
    public const int KeptTickets = 10;

    // Of a tenant whose document names no priority: only Rocket Skates has a rule for one.
    public const string DefaultPriority = "normal";

    private static readonly CrmState NoTickets = new([], 0);

    public override string Name => "crm";

    // The blue of Fourth Wall Software's own CRM, for a Company without a brand color.
    public override string DefaultBrandColor => "#2F6FDE";

    // No ticket yet, in any tenant.
    public override CrmState EmptyState(Tenant tenant)
    {
        return NoTickets;
    }

    public override CrmSettings ReadSettings(Tenant tenant, ConfigurationReader configuration)
    {
        // LairForce CRM has no ticket categories: its tickets are candidates, by their stage.
        var categories = configuration.Strings("crm.ticketCategories") ?? configuration.Strings("crm.candidates.stages") ?? [];

        return new CrmSettings(
            new TicketSettings(
                configuration.String("crm.tickets.prefix"),
                configuration.String("crm.tickets.numberFormat"),
                categories,
                configuration.String("crm.routing.defaultQueue"),
                configuration.String("crm.routing.escalateTo"),
                configuration.String("crm.routing.priority", DefaultPriority),
                configuration.Int("crm.autoClose.afterMinutes"),
                configuration.String("crm.reviews.autoReply"),
                configuration.String("crm.notifications.digest")),
            configuration.Has("crm.customers")
                ? new CustomerSettings(configuration.Bool("crm.customers.singleCustomerMode"), configuration.String("crm.customers.customerOfRecord"))
                : null,
            configuration.Has("crm.ransom")
                ? new RansomSettings(configuration.String("crm.ransom.currency"), configuration.Long("crm.ransom.defaultAmount"))
                : null,
            configuration.Bool("crm.threats.tectonicDisruption.enabled") is { } enabled ? new ThreatSettings(enabled) : null,
            configuration.Int("appUsage.seats"));
    }

    public override void MapActions(ActionMap<CrmSettings, CrmState> actions)
    {
        actions.Map<TicketRequest>(TicketsAction, CreateTicket);
        actions.Map(TectonicDisruptionAction, DisruptTectonics);
    }

    // A ticket gets the next number of the session in the tenant, and everything else from the tenant's settings.
    private static ActionOutcome<CrmState> CreateTicket(ActionContext<CrmSettings, CrmState> context, TicketRequest request)
    {
        var tickets = context.Settings.Tickets;

        // The category of the list, not the text that came: nothing a visitor sends is kept or answered.
        var category = tickets.Categories.FirstOrDefault(item => string.Equals(item, request.Category, StringComparison.Ordinal));

        if (category is null)
        {
            return context.Invalid("A ticket takes a category: one of tickets.categories of this tenant's settings.");
        }

        var created = context.State.Created + 1;
        var number = TicketNumbers.Format(tickets.NumberFormat, tickets.Prefix, created);
        var ticket = new Ticket(number, category, tickets.Priority, context.Now);

        return context.Done(
            new TicketResult(
                number,
                category,
                tickets.Priority,
                tickets.Queue,
                tickets.EscalateTo,
                context.Common.Support.ResponseMinutes,
                tickets.AutoReply),
            new CrmState([.. context.State.Tickets.TakeLast(KeptTickets - 1), ticket], created));
    }

    // Only LairForce CRM has the threat, and only while its configuration enables it. The result is canned.
    private static ActionOutcome<CrmState> DisruptTectonics(ActionContext<CrmSettings, CrmState> context)
    {
        return context.Settings.Threats switch
        {
            null => context.Refused("This desk files tickets about things that fall. It does not move tectonic plates."),
            { TectonicDisruption: false } => context.Refused("Tectonic disruption is switched off for this team. Try a friendly letter first."),
            _ => context.Done(
                new TectonicDisruptionResult(4.2, 4, "The plates moved four centimeters. Nobody was hurt, and everybody got the message."),
                context.State),
        };
    }
}

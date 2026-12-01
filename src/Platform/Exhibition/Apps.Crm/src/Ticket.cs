namespace _42.Platform.Exhibition.Apps.Crm;

// A ticket as the visitor's state keeps it.
public sealed record Ticket(string Number, string Category, string Priority, DateTimeOffset CreatedAt);

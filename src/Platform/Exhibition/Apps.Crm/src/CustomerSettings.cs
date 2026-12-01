namespace _42.Platform.Exhibition.Apps.Crm;

// crm.customers of BoomDesk, which has exactly one customer and knows him by name.
public sealed record CustomerSettings(bool? SingleCustomerMode, string? CustomerOfRecord);

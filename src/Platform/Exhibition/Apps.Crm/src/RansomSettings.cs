namespace _42.Platform.Exhibition.Apps.Crm;

// crm.ransom of LairForce CRM. The default amount is a hundred billion, so it does not fit 32 bits.
public sealed record RansomSettings(string? Currency, long? DefaultAmount);

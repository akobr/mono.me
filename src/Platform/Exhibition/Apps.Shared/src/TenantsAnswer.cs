namespace _42.Platform.Exhibition.Apps.Shared;

// GET /api/tenants. Live: whether the stage is live as the Director says it, so the application reads at its fast
// speed.
internal sealed record TenantsAnswer(IReadOnlyList<TenantView> Tenants, bool Live, DateTimeOffset Now);

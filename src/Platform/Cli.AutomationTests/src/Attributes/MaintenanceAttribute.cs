using TUnit.Core;

// In the root namespace like AreaAttribute, so a test writes [Maintenance] without a using.
namespace _42.Platform.Cli.AutomationTests;

// The housekeeping of the target (Maintenance/), not a case of the catalogue: the category Maintenance, which
// CliTest.GetSkipReason skips before the lease unless the run asks for it with Maintenance:Purge=true.
public sealed class MaintenanceAttribute() : CategoryAttribute(CliCategories.Maintenance);

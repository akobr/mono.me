using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.Extensions.Configuration;

namespace _42.Platform.Storyteller.Api.Features;

// What the section Availability of the API's own configuration turns off, on top of the app settings:
//
//   { "Availability": { "MachineKinds": { "ClientCredentials": false }, "SecretLevels": { "Hyok": false } } }
//
// Objects by name, because the arrays of a configuration merge by index and only grow by inheritance. Only false means
// something: a name that is missing or true follows the app settings, which the platform can narrow and never widen.
//
// Read leniently, never as validated options: a mistake here must not make the whole document invalid, which would roll
// back the other sections with it. What can't be understood is on the safe side: a value that is no boolean turns off.
public sealed record AvailabilitySection(
    IReadOnlyList<MachineCredentialKind> MachineKinds,
    IReadOnlyList<KeyValueProtection> SecretLevels,
    IReadOnlyList<string> Problems)
{
    public const string SectionName = "Availability";

    public const string MachineKindsName = "MachineKinds";

    public const string SecretLevelsName = "SecretLevels";

    private static readonly string[] Groups = [MachineKindsName, SecretLevelsName];

    // lockedKinds: the kinds the platform can't turn off (PlatformAvailability).
    public static AvailabilitySection Read(IConfiguration configuration, IReadOnlySet<MachineCredentialKind> lockedKinds)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(lockedKinds);

        var problems = new List<string>();
        var section = configuration.GetSection(SectionName);

        foreach (var group in section.GetChildren().Where(child => !Groups.Contains(child.Key, StringComparer.OrdinalIgnoreCase)))
        {
            problems.Add($"{group.Path} is unknown, so it is ignored; the known names are {string.Join(", ", Groups)}.");
        }

        foreach (var value in new[] { section, section.GetSection(MachineKindsName), section.GetSection(SecretLevelsName) }.Where(value => !string.IsNullOrEmpty(value.Value)))
        {
            problems.Add($"{value.Path} is not an object, so it is ignored.");
        }

        return new AvailabilitySection(
            ReadTurnedOff<MachineCredentialKind>(section.GetSection(MachineKindsName), kind => !lockedKinds.Contains(kind), problems),
            ReadTurnedOff<KeyValueProtection>(section.GetSection(SecretLevelsName), DeploymentAvailability.IsSwitchable, problems),
            problems);
    }

    private static List<T> ReadTurnedOff<T>(IConfigurationSection section, Func<T, bool> canBeTurnedOff, List<string> problems)
        where T : struct, Enum
    {
        var turnedOff = new List<T>();

        foreach (var entry in section.GetChildren())
        {
            // By its name only: Enum.TryParse takes numbers and lists of names too.
            if (!Enum.GetNames<T>().Contains(entry.Key, StringComparer.OrdinalIgnoreCase))
            {
                problems.Add($"{entry.Path} is unknown, so it is ignored; the known names are {string.Join(", ", Enum.GetNames<T>())}.");
                continue;
            }

            var value = Enum.Parse<T>(entry.Key, ignoreCase: true);
            var isBoolean = bool.TryParse(entry.Value, out var isOffered);

            if (isBoolean && isOffered)
            {
                continue;
            }

            if (!canBeTurnedOff(value))
            {
                problems.Add($"{entry.Path} can't be turned off here, so it is ignored: the API could not read its own configuration any more, or every deployment has it.");
                continue;
            }

            if (!isBoolean)
            {
                problems.Add($"{entry.Path} is neither true nor false, so it counts as false.");
            }

            turnedOff.Add(value);
        }

        return turnedOff;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers.Execution;

/// <summary>
/// The environment variables of the script of an event.
/// </summary>
internal static class EventEnvironment
{
    public const string SECRETS = "MREPO_SECRETS";

    private const string EVENT = "MREPO_EVENT";
    private const string AFFECTED = "MREPO_AFFECTED";
    private const string REASON = "MREPO_TRIGGER_REASON";

    /// <exception cref="TriggerException">A secret that the event declares has no value.</exception>
    public static IReadOnlyDictionary<string, string?> Create(PlannedEvent planned, IProcessEnvironment environment)
    {
        var variables = new Dictionary<string, string?>
        {
            [EVENT] = planned.Event,
            [AFFECTED] = string.Join('\n', planned.Affected),
            [REASON] = planned.Reason,

            // All secrets of the job. The script gets only the ones it declares.
            [SECRETS] = null,
        };

        foreach (var (name, value) in ReadSecrets(planned, environment))
        {
            variables[name] = value;
        }

        return variables;
    }

    private static Dictionary<string, string> ReadSecrets(PlannedEvent planned, IProcessEnvironment environment)
    {
        if (planned.Secrets.Count < 1)
        {
            return [];
        }

        var json = environment.GetVariable(SECRETS);

        if (string.IsNullOrWhiteSpace(json))
        {
            throw new TriggerException($"The event needs the secrets {string.Join(", ", planned.Secrets)}, but the job passes none in {SECRETS}.");
        }

        var secrets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var document = JsonDocument.Parse(json);

            foreach (var secret in document.RootElement.EnumerateObject().Where(secret => secret.Value.ValueKind is JsonValueKind.String))
            {
                secrets[secret.Name] = secret.Value.GetString()!;
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Without the message of the exception, which can quote a part of the text.
            throw new TriggerException($"{SECRETS} is no JSON object with the secrets.");
        }

        // GitHub gives an empty text for a secret that does not exist.
        var missing = planned.Secrets.Where(name => string.IsNullOrEmpty(secrets.GetValueOrDefault(name))).ToList();

        return missing.Count > 0
            ? throw new TriggerException($"The secrets {string.Join(", ", missing)} have no value. Add them to the environment '{planned.Environment}'.")
            : planned.Secrets.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(name => name, name => secrets[name]);
    }
}

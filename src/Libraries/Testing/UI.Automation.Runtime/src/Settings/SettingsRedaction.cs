using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Testing.UI.Automation.Runtime.Browsers;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.Settings;

// Keeps secrets out of logs, run descriptions and reports: a key is a secret when a segment of it contains Password,
// AccessKey, ApiKey, Secret, Token or ConnectionString (case-insensitive), e.g. Users:Pool:0:Password,
// Reporting:Testiny:ApiKey or Recording:Store:AzureBlob:ConnectionString. The query of a ContainerUrl (e.g.
// Recording:Store:AzureBlob:ContainerUrl), which may hold a SAS, is a secret too, while its address is not.
public static class SettingsRedaction
{
    public const string Mask = "***";

    private const string ContainerUrlName = "ContainerUrl";

    private const string ConnectionStringName = "ConnectionString";

    private static readonly string[] SecretWords = ["Password", "AccessKey", "ApiKey", "Secret", "Token", ConnectionStringName];

    private static readonly JsonSerializerOptions FlattenOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static bool IsSecret(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        foreach (var segment in key.Split(ConfigurationPath.KeyDelimiter))
        {
            foreach (var word in SecretWords)
            {
                if (segment.Contains(word, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // *** for a secret with a value; an empty secret stays empty, so a missing password shows. A ContainerUrl keeps its
    // address and shows its query as ***.
    public static string? Redact(string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (IsSecret(key))
        {
            return !string.IsNullOrEmpty(value) ? Mask : value;
        }

        return IsContainerUrl(key) && value is not null && QueryOf(value) is not null ? value[..(value.IndexOf('?', StringComparison.Ordinal) + 1)] + Mask : value;
    }

    // The values of the settings' secrets: of every configuration key IsSecret finds (Users:Pool:<n>:Password,
    // BrowserStack:AccessKey, Reporting:Testiny:ApiKey, Recording:Store:AzureBlob:ConnectionString, a consumer's own),
    // the account key and the SAS of every connection string, the query of every ContainerUrl, the signature (sig) of
    // these two as written and URL-decoded, the bound pool passwords, access key and connection string, and the password
    // in the user info of Target:BaseUrl (https://user:password@host/), as written and URL-decoded.
    public static IReadOnlyList<string> SecretValues(UiAutomationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var values = new List<string>();
        foreach (var (key, value) in settings.Configuration.AsEnumerable())
        {
            if (!string.IsNullOrEmpty(value) && IsSecret(key))
            {
                values.Add(value);
                if (key.Contains(ConnectionStringName, StringComparison.OrdinalIgnoreCase))
                {
                    AddConnectionStringSecrets(values, value);
                }
            }
            else if (IsContainerUrl(key))
            {
                AddQuery(values, value);
            }
        }

        values.AddRange(settings.Users.Pool.Select(user => user.Password).OfType<string>());
        if (settings.BrowserStack.AccessKey is { } accessKey)
        {
            values.Add(accessKey);
        }

        if (settings.Recording.Store.AzureBlob.ConnectionString is { } connectionString)
        {
            values.Add(connectionString);
            AddConnectionStringSecrets(values, connectionString);
        }

        AddQuery(values, settings.Recording.Store.AzureBlob.ContainerUrl);

        if (Uri.TryCreate(settings.Target.BaseUrl?.Trim(), UriKind.Absolute, out var target) && target.UserInfo.IndexOf(':', StringComparison.Ordinal) is var colon and >= 0)
        {
            var password = target.UserInfo[(colon + 1)..];
            values.Add(password);
            values.Add(Uri.UnescapeDataString(password));
        }

        return values.Where(value => value.Trim().Length > 0).Distinct(StringComparer.Ordinal).ToArray();
    }

    // Replaces every secret value of the settings (SecretValues) by ***, as is, trimmed, URL-encoded and JSON-escaped;
    // with includeEmails also the pool users' e-mail addresses, which no report shows. For text that leaves the process:
    // failure messages and stack traces, logs. Built from the settings as they are now.
    public static Func<string?, string> CreateRedactor(UiAutomationSettings settings, bool includeEmails = false)
    {
        ArgumentNullException.ThrowIfNull(settings);

        IEnumerable<string?> values = SecretValues(settings);
        if (includeEmails)
        {
            values = values.Concat(settings.Users.Pool.Select(user => user.Email));
        }

        return new SecretRedactor(values).Redact;
    }

    // The secret keys of the configuration whose value is too short to be redacted (SecretRedactor.MinimumLength).
    internal static IEnumerable<string> ShortSecretKeys(UiAutomationSettings settings)
    {
        return settings.Configuration.AsEnumerable()
            .Where(pair => IsSecret(pair.Key) && pair.Value?.Trim().Length is > 0 and < SecretRedactor.MinimumLength)
            .Select(pair => pair.Key)
            .Order(StringComparer.OrdinalIgnoreCase);
    }

    // Every key of the configuration and every effective value of the eight sections (defaults included), sorted; a
    // secret key shows ***, and a secret value elsewhere (the password in Target:BaseUrl) too.
    internal static string Describe(UiAutomationSettings settings)
    {
        var redactor = new SecretRedactor(SecretValues(settings));
        var values = new SortedDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, value) in settings.Configuration.AsEnumerable())
        {
            if (value is not null)
            {
                values[key] = value;
            }
        }

        Flatten(values, "Target", settings.Target);
        Flatten(values, "Browser", settings.Browser);
        Flatten(values, "Execution", settings.Execution);
        Flatten(values, "Users", settings.Users);
        Flatten(values, "BrowserStack", settings.BrowserStack);
        Flatten(values, "Reporting", settings.Reporting);
        Flatten(values, "Recording", settings.Recording);
        Flatten(values, "Output", settings.Output);

        return string.Join(Environment.NewLine, values.Select(pair => $"{pair.Key} = {redactor.Redact(Redact(pair.Key, pair.Value))}"));
    }

    // Whether the key's last segment is ContainerUrl.
    private static bool IsContainerUrl(string key)
    {
        var colon = key.LastIndexOf(ConfigurationPath.KeyDelimiter[0]);
        return string.Equals(key[(colon + 1)..], ContainerUrlName, StringComparison.OrdinalIgnoreCase);
    }

    // The query of a URL after its '?', without a fragment; null without one.
    private static string? QueryOf(string? url)
    {
        var question = url?.IndexOf('?', StringComparison.Ordinal) ?? -1;
        if (question < 0)
        {
            return null;
        }

        var query = url![(question + 1)..];
        var hash = query.IndexOf('#', StringComparison.Ordinal);
        query = hash < 0 ? query : query[..hash];
        return query.Trim().Length == 0 ? null : query;
    }

    // The query of a container's URL, and its signature as written and URL-decoded.
    private static void AddQuery(List<string> values, string? url)
    {
        if (QueryOf(url) is { } query)
        {
            AddSas(values, query);
        }
    }

    // The secrets of a storage connection string, which a message may show without the rest of it: AccountKey=…, and
    // SharedAccessSignature=… with its signature.
    private static void AddConnectionStringSecrets(List<string> values, string connectionString)
    {
        foreach (var part in connectionString.Split(';', StringSplitOptions.TrimEntries))
        {
            var equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0)
            {
                continue;
            }

            var name = part[..equals];
            var value = part[(equals + 1)..];
            if (string.Equals(name, "AccountKey", StringComparison.OrdinalIgnoreCase))
            {
                values.Add(value);
            }
            else if (string.Equals(name, "SharedAccessSignature", StringComparison.OrdinalIgnoreCase))
            {
                AddSas(values, value.TrimStart('?'));
            }
        }
    }

    // A SAS (sv=…&sig=…), and its signature as written and URL-decoded.
    private static void AddSas(List<string> values, string query)
    {
        values.Add(query);
        foreach (var parameter in query.Split('&'))
        {
            if (parameter.StartsWith("sig=", StringComparison.OrdinalIgnoreCase) && parameter.Length > "sig=".Length)
            {
                values.Add(parameter["sig=".Length..]);
                values.Add(Uri.UnescapeDataString(parameter["sig=".Length..]));
            }
        }
    }

    private static void Flatten(IDictionary<string, string?> values, string section, object value)
    {
        Flatten(values, section, JsonSerializer.SerializeToElement(value, value.GetType(), FlattenOptions));
    }

    private static void Flatten(IDictionary<string, string?> values, string key, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    Flatten(values, ConfigurationPath.Combine(key, property.Name), property.Value);
                }

                break;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Flatten(values, ConfigurationPath.Combine(key, index.ToString(System.Globalization.CultureInfo.InvariantCulture)), item);
                    index++;
                }

                break;

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                break;

            case JsonValueKind.String:
                values[key] = element.GetString();
                break;

            case JsonValueKind.True:
            case JsonValueKind.False:
                values[key] = element.ValueKind == JsonValueKind.True ? "true" : "false";
                break;

            default:
                values[key] = element.GetRawText();
                break;
        }
    }
}

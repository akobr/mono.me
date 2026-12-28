using System.Text.Json;
using System.Text.RegularExpressions;

using _42.Platform.Storyteller.KeyValues;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Accessing;

// What a write consent never allows inside a write it covers (docs/Platform/Storyteller/access.md#write-consents). Every
// check does nothing outside a WriteConsentScope, so the services call it for each write.
//
// A binding is evaluated for whoever reads the resolved configuration, with that caller's right to secrets. So an app that
// may write but never read a secret must not add one: @secret(...) under a harmless name, or a $binding envelope that
// gives a secret away bit by bit, would run later for somebody who may read secrets.
public static partial class WriteConsentLimits
{
    private static readonly string[] EnvelopeParts = ["$binding", "$definition", "$context"];

    // A key of a public pair, written out: it can't reach a secret, because the source declines one.
    [GeneratedRegex(@"\A@(public\([A-Za-z0-9_.]+\)|\([A-Za-z0-9_.]+, ?public\))\z", RegexOptions.CultureInvariant)]
    private static partial Regex PublicBinding { get; }

    // The content of a configuration or a template to store in place of the stored one (null when there is none): every
    // binding in it must already be at the same place.
    public static void EnsureNoNewBinding(JToken content, JToken? stored)
    {
        if (WriteConsentScope.IsActive && FindNewBinding(content, stored) is { } binding)
        {
            throw NotEnough($"it adds or changes a binding at '{binding.Path}'. A binding runs with the rights of whoever reads the configuration, so a client app may add none but @public(key).");
        }
    }

    // The Values of an annotation: a $binding envelope that reads them can put them in its result, whose bindings run too.
    public static void EnsureNoNewBinding(Annotation annotation, Annotation? stored)
    {
        if (WriteConsentScope.IsActive && annotation.Values is { Count: > 0 } values
            && FindNewBinding(ToToken(values), stored?.Values is { } storedValues ? ToToken(storedValues) : null) is { } binding)
        {
            throw NotEnough($"the value '{binding.Path}' of '{annotation.AnnotationKey}' is a binding. A binding runs with the rights of whoever reads the configuration, so a client app may add none.");
        }
    }

    // The value of a public key/value pair, for the same reason. A reference to a secret of a vault is refused too: the
    // application that reads the pair resolves it with its own rights. A secret pair is refused by the rights of the caller.
    public static void EnsurePlainValue(string key, string value, string? contentType)
    {
        if (!WriteConsentScope.IsActive)
        {
            return;
        }

        if (KeyValueContentTypes.IsReference(contentType))
        {
            throw NotEnough($"the value of '{key}' refers to a secret.");
        }

        if (IsBindingString(value))
        {
            throw NotEnough($"the value of '{key}' is a binding. A binding runs with the rights of whoever reads the configuration, so a client app may add none.");
        }
    }

    // Writing a deleted key creates it anew, and the deleted annotation is gone for good.
    public static void EnsureNotRecreated(AnnotationKey deletedKey)
    {
        if (WriteConsentScope.IsActive)
        {
            throw new ConflictException(
                $"The annotation '{deletedKey}' is deleted, and creating it again would lose what can still be restored; restore it first.",
                ErrorCodes.AnnotationDeleted);
        }
    }

    public static AccessDeniedException NotEnough(string reason)
    {
        return new AccessDeniedException(
            $"No write consent of the person covers this change: {reason} The person makes it themselves, in the admin UI or with sform.",
            ErrorCodes.WriteConsentNotEnough);
    }

    // The first binding of the content that isn't at the same place of the stored one. An envelope counts as a whole, and
    // each of its parts makes one: a document is merged over those of its ancestors, so a $definition alone would change
    // what an ancestor's envelope does with its secrets.
    internal static JToken? FindNewBinding(JToken content, JToken? stored)
    {
        if (stored is not null && JToken.DeepEquals(content, stored))
        {
            return null;
        }

        switch (content)
        {
            case JValue { Type: JTokenType.String } value:
                return IsBindingString(value.Value<string>()) && !PublicBinding.IsMatch(value.Value<string>()!) ? value : null;

            case JArray array:
                var storedArray = stored as JArray;
                return array
                    .Select((item, index) => FindNewBinding(item, index < storedArray?.Count ? storedArray[index] : null))
                    .FirstOrDefault(binding => binding is not null);

            case JObject obj:
                return IsEnvelope(obj)
                    ? obj
                    : obj.Properties()
                        .Select(property => FindNewBinding(property.Value, (stored as JObject)?[property.Name]))
                        .FirstOrDefault(binding => binding is not null);

            default:
                return null;
        }
    }

    // As ConfigurationBindingResolver tells it.
    private static bool IsBindingString(string? value)
    {
        return value is ['@', ..];
    }

    private static bool IsEnvelope(JObject content)
    {
        return EnvelopeParts.Any(content.ContainsKey);
    }

    private static JToken ToToken(IReadOnlyDictionary<string, object> values)
    {
        return JToken.Parse(JsonSerializer.Serialize(values));
    }
}

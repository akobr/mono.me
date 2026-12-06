using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Api.Security;

// The machine scopes of the watch of a view's change events: the read scope of each kind of event, as the reads of the
// kind need it. Annotation.Read for annotation events, Configuration.Read for configuration events and for key/value
// events (the key/value reads use Configuration.Read, KeyValuesHttp). A machine needs the scope of every kind it asks
// for, stored on it and carried by its credentials; asking for none, one of them, and it watches the kinds they read.
// Users need no scopes: the Reader role decides.
public static class ChangeEventScopes
{
    // The reason of the refusal of key/value events to a machine restricted to an annotation.
    public const string KeyValueEventsSpanTheProject = "key/value events span the whole project";

    private static readonly IReadOnlyList<MachineScope> AnnotationScopes = [MachineScope.AnnotationRead];
    private static readonly IReadOnlyList<MachineScope> ConfigurationScopes = [MachineScope.ConfigurationRead];

    // The read scopes of every kind, any one of which lets a machine watch.
    public static IReadOnlyList<MachineScope> ReadScopes { get; } = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead];

    public static IReadOnlyList<MachineScope> GetScopes(ChangeKind kind)
    {
        return kind == ChangeKind.Annotation ? AnnotationScopes : ConfigurationScopes;
    }

    // The scopes of every kind, each once, in the order of the kinds.
    public static IReadOnlyList<MachineScope> GetScopes(IEnumerable<ChangeKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        return kinds.Order().SelectMany(GetScopes).Distinct().ToList();
    }

    // The kinds whose scopes are all granted; without key/value events for a machine restricted to an annotation.
    public static IReadOnlySet<ChangeKind> GetReadableKinds(IReadOnlySet<MachineScope> granted, bool isRestricted)
    {
        ArgumentNullException.ThrowIfNull(granted);
        return ChangeEventTypes.Kinds
            .Where(kind => GetScopes(kind).All(granted.Contains))
            .Where(kind => !isRestricted || kind != ChangeKind.KeyValue)
            .ToHashSet();
    }
}

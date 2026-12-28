using System.Collections.Frozen;

using _42.Platform.Storyteller.Api.V1;

using Microsoft.Azure.Functions.Worker.Http;

namespace _42.Platform.Storyteller.Api.Security;

// The writes a write consent of the person allows to a client app that may otherwise only read
// (ActorRestrictions.ReadOnlyWithoutConsent; ActorRestrictionMiddleware). Function names, which are their operation ids
// too. Only the content of a project, whose audit stamp names the app; the route of each names the
// organization and the project the consent is for. Everything else stays refused: a new write route is, until somebody
// adds it here.
//
// Not here on purpose: permanent deletes; DeleteTemplate, the deletes of schemas and RestoreKeyValues, which record nobody; the import of
// key/values and of a view, which replace a whole view in one call; what decides about secrets (protect, the policy, the
// recipients); machines, issuers, certificates, settings and views; and everything about access.
internal static class WriteConsentOperations
{
    // How an app asks for a consent: the one write that needs none.
    public const string Request = nameof(WriteConsentsHttp.RequestWriteConsent);

    public static readonly FrozenSet<string> All = FrozenSet.ToFrozenSet(
    [
        nameof(AnnotationsHttp.SetAnnotation),
        nameof(AnnotationsHttp.PatchAnnotation),
        nameof(AnnotationsHttp.SetAnnotations),
        nameof(AnnotationsHttp.SetAnnotationsSimple),
        nameof(AnnotationsHttp.DeleteAnnotation),
        nameof(AnnotationsHttp.RestoreAnnotations),
        nameof(ConfigurationHttp.SetConfiguration),
        nameof(ConfigurationHttp.PatchConfiguration),
        nameof(ConfigurationHttp.DeleteConfiguration),
        nameof(ConfigurationHttp.RestoreConfigurationVersion),
        nameof(ConfigurationSchemaHttp.SetConfigurationSchema),
        nameof(ConfigurationSchemaHttp.SetAnnotationSchema),
        nameof(ConfigurationSchemaHttp.SetDescendantTypeSchema),
        nameof(ConfigurationSchemaHttp.RestoreSchemaVersion),
        nameof(ConfigurationSchemaHttp.RestoreAnnotationSchemaVersion),
        nameof(ConfigurationSchemaHttp.RestoreDescendantTypeSchemaVersion),
        nameof(TemplateHttp.SetTemplate),
        nameof(TemplateHttp.PatchTemplate),
        nameof(TemplateHttp.RestoreTemplateVersion),
        nameof(KeyValuesHttp.SetKeyValue),
        nameof(KeyValuesHttp.DeleteKeyValue),
    ],
    StringComparer.Ordinal);

    // DeleteKeyValue is a permanent delete with ?permanent=true, read as its handler reads it.
    public static bool CanBeAllowed(string functionName, HttpRequestData request)
    {
        return All.Contains(functionName)
            && !(functionName == nameof(KeyValuesHttp.DeleteKeyValue) && KeyValueQuery.GetBool(request, Definitions.Parameters.Permanent));
    }
}

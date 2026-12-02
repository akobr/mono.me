using System.Text.Json;

using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.Hosting;

namespace _42.Platform.Exhibition.Director.Writing;

// A write of the catalog as a call of the platform: where it goes in the stage and what it carries.
internal sealed record PlannedWrite(WriteKind Kind, string Key, string Method, string Path, string ContentType, JsonElement Body)
{
    public const string JsonPatchContentType = "application/json-patch+json";
    public const string MergePatchContentType = "application/merge-patch+json";
    public const string JsonContentType = "application/json";

    public static PlannedWrite Create(DirectorStageOptions stage, WriteKind kind, string key, JsonElement body)
    {
        var (method, contentType, route) = kind switch
        {
            WriteKind.ConfigurationPatch => (HttpMethods.Patch, JsonPatchContentType, "configuration"),
            WriteKind.AnnotationPatch => (HttpMethods.Patch, MergePatchContentType, "annotations"),
            _ => (HttpMethods.Put, JsonContentType, "key-values"),
        };

        // The path as the SDK builds it, below the base of the API.
        var path = $"/v1/{Uri.EscapeDataString(stage.Organization)}/{Uri.EscapeDataString(stage.Project)}/{Uri.EscapeDataString(stage.View)}/{route}/{Uri.EscapeDataString(key)}";

        return new PlannedWrite(kind, key, method, path, contentType, body);
    }

    public WriteRequestView ToView()
    {
        return new WriteRequestView(Method, Path, ContentType, Body);
    }
}

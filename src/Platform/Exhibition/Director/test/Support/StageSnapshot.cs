using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// Everything the stage in memory holds and shows, as one text: every annotation with its status, every stored
// document, every pair, and the resolved document of every AppUsage and JobInstance. Two snapshots are equal when
// nothing on the stage differs.
internal static class StageSnapshot
{
    public static async Task<string> TakeAsync(ExhibitStage stage, DateTimeOffset now)
    {
        var all = new JObject();

        foreach (var key in stage.AnnotationKeys)
        {
            var annotation = stage.GetAnnotation(key);

            // the platform reads a missing IsDisabled as false, and a restore stores the false
            if (annotation["IsDisabled"] is JValue { Type: JTokenType.Boolean } disabled && !disabled.Value<bool>())
            {
                annotation.Remove("IsDisabled");
            }

            all[$"annotation {key}"] = annotation;
            all[$"status {key}"] = stage.GetStatus(key, now).ToString();

            if (stage.GetVersion(key) > 0)
            {
                all[$"configuration {key}"] = stage.GetOwnConfiguration(key);
            }

            if (key.StartsWith("exe.", StringComparison.Ordinal) || key.StartsWith("uxe.", StringComparison.Ordinal))
            {
                all[$"resolved {key}"] = await stage.ResolveAsync(key, now);
            }
        }

        foreach (var key in stage.KeyValueKeys)
        {
            var pair = stage.GetKeyValue(key)!;
            all[$"pair {key}"] = new JObject { ["Value"] = pair.Value, ["ContentType"] = pair.ContentType, ["Protection"] = pair.Protection.ToString() };
        }

        return all.ToString();
    }
}

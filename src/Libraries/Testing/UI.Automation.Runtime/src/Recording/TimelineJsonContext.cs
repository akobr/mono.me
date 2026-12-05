using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Testing.UI.Automation.Runtime.Recording.Review;

namespace _42.Testing.UI.Automation.Runtime.Recording;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RecordingTimeline))]
[JsonSerializable(typeof(RecordingReviewFile))]
internal sealed partial class TimelineJsonContext : JsonSerializerContext
{
}

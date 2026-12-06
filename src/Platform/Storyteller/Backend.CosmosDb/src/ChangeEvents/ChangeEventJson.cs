using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.ChangeEvents;

// Reads the items of the change records and the event logs from the streams of Cosmos DB. Dates stay strings until a
// typed property reads them, so the record's time is read as it was written and no subject or id is taken for a date.
internal static class ChangeEventJson
{
    public static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
    {
        DateParseHandling = DateParseHandling.None,
        NullValueHandling = NullValueHandling.Ignore,
    });

    public static JObject Load(Stream stream)
    {
        using var reader = new JsonTextReader(new StreamReader(stream)) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    // The items of a page of a query or of ReadMany.
    public static IEnumerable<JObject> Documents(Stream stream)
    {
        return Load(stream)["Documents"] is JArray items ? items.Children<JObject>() : Enumerable.Empty<JObject>();
    }

    public static T Deserialize<T>(JToken token)
    {
        return token.ToObject<T>(Serializer)
               ?? throw new InvalidOperationException($"A stored item is not a {typeof(T).Name}.");
    }
}

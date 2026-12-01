using _42.Platform.Storyteller.ConfigurationFormats;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Sdk.Configuring.Engine;

// The sections of a source: the top-level members of a document that reach IConfiguration. The server's document is never
// changed, since the cache keeps it as it came; a selection is a copy.
internal static class DocumentSections
{
    // More members left out than this are counted, not listed.
    public const int MaxListed = 20;

    // The content to apply: the content itself without sections, when it is not an object (refused later as today), or
    // when nothing is left out; otherwise a copy that holds the members of the sections, in document order. A parented
    // property is cloned when it is added to the copy.
    public static JToken? Select(JToken? content, IReadOnlySet<string>? sections)
    {
        if (sections is null || content is not JObject document)
        {
            return content;
        }

        if (document.Properties().All(property => sections.Contains(property.Name)))
        {
            return content;
        }

        return new JObject(document.Properties().Where(property => sections.Contains(property.Name)));
    }

    // The members left out: their count, and the first MaxListed of them as JSON paths ($.name, or $['name'] escaped),
    // which never hold a value.
    public static (int Count, IReadOnlyList<string> Paths) LeftOut(JToken? content, IReadOnlySet<string>? sections)
    {
        if (sections is null || content is not JObject document)
        {
            return (0, []);
        }

        var names = document.Properties()
            .Select(property => property.Name)
            .Where(name => !sections.Contains(name))
            .ToList();

        return (names.Count, names.Take(MaxListed).Select(name => JsonPaths.Property(JsonPaths.Root, name)).ToList());
    }
}

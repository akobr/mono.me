using System.Globalization;
using System.Text.Json;

namespace _42.Platform.Exhibition.Director.Catalog;

// A value of a catalog file together with where it stands, so a broken rule names the file and the place.
internal readonly struct CatalogNode
{
    public CatalogNode(string file, string where, JsonElement element)
    {
        File = file;
        Where = where;
        Element = element;
    }

    public string File { get; }

    // The place in the file, as steps[0].write.apply; empty for the root.
    public string Where { get; }

    public JsonElement Element { get; }

    public JsonValueKind Kind => Element.ValueKind;

    public CatalogNode Member(string name)
    {
        return TryMember(name, out var member) ? member : throw Fail($"the member '{name}' is missing.");
    }

    public bool TryMember(string name, out CatalogNode member)
    {
        RequireObject();

        if (Element.TryGetProperty(name, out var value))
        {
            member = new CatalogNode(File, Where.Length == 0 ? name : $"{Where}.{name}", value);
            return true;
        }

        member = default;
        return false;
    }

    public void RequireObject()
    {
        if (Kind != JsonValueKind.Object)
        {
            throw Fail("must be an object.");
        }
    }

    // The names of an object in the order of the file. A name twice is a mistake that JSON itself lets pass.
    public IReadOnlyList<string> MemberNames()
    {
        RequireObject();

        var names = new List<string>();

        foreach (var property in Element.EnumerateObject())
        {
            if (names.Contains(property.Name, StringComparer.Ordinal))
            {
                throw Fail($"the member '{property.Name}' is there twice.");
            }

            names.Add(property.Name);
        }

        return names;
    }

    // A typo in a name, as "restor", would otherwise be a member that is silently not there.
    public void AllowOnly(params string[] names)
    {
        var unknown = MemberNames().FirstOrDefault(name => !names.Contains(name, StringComparer.Ordinal));

        if (unknown is not null)
        {
            throw Fail($"the member '{unknown}' is not known; the members are {string.Join(", ", names)}.");
        }
    }

    public string Text()
    {
        return Kind == JsonValueKind.String && Element.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text
            : throw Fail("must be a text that is not empty.");
    }

    public int WholeNumber(int minimum, int maximum)
    {
        return Kind == JsonValueKind.Number && Element.TryGetInt32(out var number) && number >= minimum && number <= maximum
            ? number
            : throw Fail(string.Create(CultureInfo.InvariantCulture, $"must be a whole number from {minimum} to {maximum}."));
    }

    public IReadOnlyList<CatalogNode> Items()
    {
        if (Kind != JsonValueKind.Array)
        {
            throw Fail("must be an array.");
        }

        var items = new List<CatalogNode>();
        var index = 0;

        foreach (var item in Element.EnumerateArray())
        {
            items.Add(new CatalogNode(File, string.Create(CultureInfo.InvariantCulture, $"{Where}[{index}]"), item));
            index++;
        }

        return items;
    }

    public IReadOnlyList<string> Texts()
    {
        return Items().Select(item => item.Text()).ToList();
    }

    public ScenarioCatalogException Fail(string rule)
    {
        return new ScenarioCatalogException(File, Where.Length == 0 ? rule : $"{Where}: {rule}");
    }
}

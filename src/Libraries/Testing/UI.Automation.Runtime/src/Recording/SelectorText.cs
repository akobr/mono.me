using System.Globalization;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// A Playwright selector as people read it, for the captions and the timeline. The parts of a chain (" >> ") are joined
// with " › ": internal:role=button[name="Create"i] is button "Create", internal:label="Keys"i is field "Keys", and
// internal:text, internal:testid and internal:attr (placeholder, alt text, title) read alike. Filters attach to the
// part before them: nth=0 (first), nth=-1 (last), nth=n, visible=true, and the nested selectors of or, and, has and
// has-not ("button "Save" or heading "Error"", "row with text "x""). A Locator.Describe description (internal:describe)
// replaces everything before it. Any other part (CSS, XPath) is kept as it is.
public static class SelectorText
{
    private const string Separator = " >> ";

    public static string Describe(string? selector)
    {
        if (string.IsNullOrWhiteSpace(selector))
        {
            return "the page";
        }

        var parts = new List<string>();
        foreach (var raw in Split(selector))
        {
            var part = raw.Trim();
            if (part.Length == 0 || part == "internal:control=enter-frame")
            {
                continue;
            }

            if (TryValue(part, "internal:describe=", out var description))
            {
                parts.Clear();
                parts.Add(description);
            }
            else if (TryNth(part) is { } nth)
            {
                Attach(parts, $"({nth})");
            }
            else if (part == "visible=true")
            {
                Attach(parts, "(visible)");
            }
            else if (TryNested(part, "internal:or=") is { } either)
            {
                Attach(parts, $"or {either}");
            }
            else if (TryNested(part, "internal:and=") is { } both)
            {
                Attach(parts, $"and {both}");
            }
            else if (TryNested(part, "internal:has=") is { } has)
            {
                Attach(parts, $"with {has}");
            }
            else if (TryNested(part, "internal:has-not=") is { } hasNot)
            {
                Attach(parts, $"without {hasNot}");
            }
            else if (TryValue(part, "internal:has-text=", out var hasText))
            {
                Attach(parts, $"with text {hasText}");
            }
            else if (TryValue(part, "internal:has-not-text=", out var hasNotText))
            {
                Attach(parts, $"without text {hasNotText}");
            }
            else if (TryNested(part, "internal:chain=") is { } chained)
            {
                parts.Add(chained);
            }
            else
            {
                parts.Add(Part(part));
            }
        }

        return parts.Count == 0 ? selector.Trim() : string.Join(" › ", parts);
    }

    // A filter of the part before it (nth, or, has, …): "row with text "x" (first)".
    private static void Attach(List<string> parts, string text)
    {
        if (parts.Count == 0)
        {
            parts.Add(text);
        }
        else
        {
            parts[^1] = $"{parts[^1]} {text}";
        }
    }

    // internal:has="internal:role=row" → the description of the inner selector.
    private static string? TryNested(string part, string prefix)
    {
        if (!part.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var rest = part[prefix.Length..];
        return rest.StartsWith('"') && ReadQuoted(rest, 0, out var inner, out _) ? Describe(inner) : Describe(rest);
    }

    private static string Part(string part)
    {
        if (part.StartsWith("internal:role=", StringComparison.Ordinal))
        {
            return Role(part["internal:role=".Length..]);
        }

        if (TryValue(part, "internal:label=", out var label))
        {
            return $"field {label}";
        }

        if (TryValue(part, "internal:text=", out var text))
        {
            return $"text {text}";
        }

        if (part.StartsWith("internal:testid=[", StringComparison.Ordinal) && Attribute(part["internal:testid=".Length..]) is { } testId)
        {
            return $"test id {testId.Value}";
        }

        if (part.StartsWith("internal:attr=[", StringComparison.Ordinal) && Attribute(part["internal:attr=".Length..]) is { } attribute)
        {
            return attribute.Name switch
            {
                "placeholder" => $"field with placeholder {attribute.Value}",
                "alt" => $"image {attribute.Value}",
                "title" => $"element titled {attribute.Value}",
                _ => $"[{attribute.Name}={attribute.Value}]",
            };
        }

        return part;
    }

    // button[name="Create"i][checked=true] → button "Create"; a role without a name stays the role.
    private static string Role(string value)
    {
        var bracket = value.IndexOf('[', StringComparison.Ordinal);
        var role = bracket < 0 ? value : value[..bracket];
        var rest = bracket < 0 ? string.Empty : value[bracket..];
        var name = (string?)null;
        var flags = new List<string>();

        while (rest.Length > 0 && rest[0] == '[' && Attribute(rest, out var consumed) is { } attribute)
        {
            if (attribute.Name == "name")
            {
                name = attribute.Value;
            }
            else if ((attribute.Name is "checked" or "disabled" or "expanded" or "pressed" or "selected") && attribute.Value == "true")
            {
                flags.Add(attribute.Name);
            }
            else if (attribute.Name == "level")
            {
                flags.Add($"level {attribute.Value}");
            }

            rest = rest[consumed..];
        }

        var text = name is null ? role : $"{role} {name}";
        return flags.Count == 0 ? text : $"{text} ({string.Join(", ", flags)})";
    }

    private static (string Name, string Value)? Attribute(string value)
    {
        return Attribute(value, out _);
    }

    // [name="value"i] or [name=value] at the start of the text; the value as it reads ("value", /regex/, true).
    private static (string Name, string Value)? Attribute(string value, out int consumed)
    {
        consumed = 0;
        if (value.Length < 3 || value[0] != '[')
        {
            return null;
        }

        var equals = value.IndexOf('=', StringComparison.Ordinal);
        if (equals < 0)
        {
            return null;
        }

        var name = value[1..equals];
        var position = equals + 1;
        string shown;
        if (position < value.Length && value[position] == '"')
        {
            if (ReadQuoted(value, position, out var text, out var end) is false)
            {
                return null;
            }

            shown = Quote(text);
            position = end;
            while (position < value.Length && value[position] is 'i' or 's')
            {
                position++;
            }
        }
        else if (position < value.Length && value[position] == '/')
        {
            // A regular expression: its closing slash, past escapes and character classes ([12] holds a ']').
            var end = RegexEnd(value, position);
            if (end < 0)
            {
                return null;
            }

            position = end + 1;
            while (position < value.Length && char.IsAsciiLetter(value[position]))
            {
                position++;
            }

            shown = value[(equals + 1)..position];
        }
        else
        {
            var close = value.IndexOf(']', position);
            if (close < 0)
            {
                return null;
            }

            shown = value[position..close];
            position = close;
        }

        if (position >= value.Length || value[position] != ']')
        {
            return null;
        }

        consumed = position + 1;
        return (name, shown);
    }

    // internal:label="Keys"i → "Keys"; internal:text=/^Save$/ → /^Save$/.
    private static bool TryValue(string part, string prefix, out string value)
    {
        value = string.Empty;
        if (!part.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = part[prefix.Length..];
        if (rest.StartsWith('"') && ReadQuoted(rest, 0, out var text, out _))
        {
            value = prefix == "internal:describe=" ? text : Quote(text);
            return true;
        }

        value = rest;
        return true;
    }

    private static string? TryNth(string part)
    {
        if (!part.StartsWith("nth=", StringComparison.Ordinal) || !int.TryParse(part[4..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
        {
            return null;
        }

        return index switch
        {
            0 => "first",
            -1 => "last",
            _ when index > 0 => $"#{index + 1}",
            _ => $"#{index}",
        };
    }

    // A JSON-style string starting at the quote; end is the position after its closing quote.
    private static bool ReadQuoted(string value, int start, out string text, out int end)
    {
        var builder = new StringBuilder();
        for (var position = start + 1; position < value.Length; position++)
        {
            var character = value[position];
            if (character == '\\' && position + 1 < value.Length)
            {
                position++;
                builder.Append(value[position] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    var escaped => escaped,
                });
                continue;
            }

            if (character == '"')
            {
                text = builder.ToString();
                end = position + 1;
                return true;
            }

            builder.Append(character);
        }

        text = string.Empty;
        end = value.Length;
        return false;
    }

    private static string Quote(string text)
    {
        return $"\"{text}\"";
    }

    // The parts of a chain, without splitting inside a quoted value.
    private static IEnumerable<string> Split(string selector)
    {
        var start = 0;
        var quoted = false;
        for (var position = 0; position < selector.Length; position++)
        {
            var character = selector[position];
            if (character == '\\' && quoted)
            {
                position++;
                continue;
            }

            if (character == '"')
            {
                quoted = !quoted;
                continue;
            }

            if (!quoted && string.CompareOrdinal(selector, position, Separator, 0, Separator.Length) == 0)
            {
                yield return selector[start..position];
                start = position + Separator.Length;
                position = start - 1;
            }
        }

        yield return selector[start..];
    }

    // The index of the slash that closes the regular expression opening at start; -1 when there is none.
    private static int RegexEnd(string value, int start)
    {
        var inClass = false;
        for (var index = start + 1; index < value.Length; index++)
        {
            switch (value[index])
            {
                case '\\':
                    index++;
                    break;
                case '[':
                    inClass = true;
                    break;
                case ']' when inClass:
                    inClass = false;
                    break;
                case '/' when !inClass:
                    return index;
            }
        }

        return -1;
    }
}

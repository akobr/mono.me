using System.Text.Json;

namespace _42.Platform.Exhibition.Director.Catalog;

// The shape of the body of a write, by its kind, and what the body writes to (its targets). An apply and its restore
// must have the same targets: otherwise a restore would leave a value behind.
internal static class WriteRules
{
    private const string ValuesMember = "Values";
    private const string IsDisabledMember = "IsDisabled";
    private const string ExpiresAtMember = "ExpiresAt";
    private const string ValueMember = "Value";
    private const string ContentTypeMember = "ContentType";
    private const string ReplaceOperation = "replace";

    public static WriteKind ReadKind(CatalogNode node)
    {
        var text = node.Text();

        return Enum.GetNames<WriteKind>().Contains(text, StringComparer.Ordinal)
            ? Enum.Parse<WriteKind>(text)
            : throw node.Fail($"must be one of {string.Join(", ", Enum.GetNames<WriteKind>())}.");
    }

    // The key is a segment of the path of the call, so it has only the characters of an annotation key or a pair's key.
    public static string ReadKey(CatalogNode node)
    {
        var key = node.Text();

        return key.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_')
            ? key
            : throw node.Fail("must be a key of letters, digits, dots, hyphens and underscores.");
    }

    // Checks the body and answers its targets: the JSON pointers of a patch, the members of a merge patch (a value of
    // Values by its name), or the value of a pair.
    public static IReadOnlyList<string> ReadTargets(CatalogNode body, WriteKind kind)
    {
        var targets = kind switch
        {
            WriteKind.ConfigurationPatch => ReadPatchTargets(body),
            WriteKind.AnnotationPatch => ReadMergeTargets(body),
            _ => ReadPairTargets(body),
        };

        var twice = targets.GroupBy(target => target, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);

        return twice is null ? targets : throw body.Fail($"writes '{twice.Key}' twice.");
    }

    public static void RequireSameTargets(CatalogNode restore, IReadOnlyList<string> applied, IReadOnlyList<string> restored)
    {
        if (!applied.ToHashSet(StringComparer.Ordinal).SetEquals(restored))
        {
            throw restore.Fail($"must write the same as apply ({string.Join(", ", applied)}), not {string.Join(", ", restored)}.");
        }
    }

    private static List<string> ReadPatchTargets(CatalogNode body)
    {
        var operations = body.Items();

        if (operations.Count == 0)
        {
            throw body.Fail("must have at least one operation.");
        }

        var targets = new List<string>();

        foreach (var operation in operations)
        {
            operation.AllowOnly("op", "path", "value");

            if (!string.Equals(operation.Member("op").Text(), ReplaceOperation, StringComparison.Ordinal))
            {
                throw operation.Fail("the op must be replace: a scenario changes a value that the data set has.");
            }

            var path = operation.Member("path");
            var pointer = path.Text();

            if (pointer.Length < 2 || pointer[0] != '/' || pointer[^1] == '/')
            {
                throw path.Fail("must be a JSON pointer to a member, as /crm/tickets/prefix.");
            }

            // any JSON value is one, null too
            operation.Member("value");
            targets.Add(pointer);
        }

        return targets;
    }

    private static List<string> ReadMergeTargets(CatalogNode body)
    {
        body.AllowOnly(ValuesMember, IsDisabledMember, ExpiresAtMember);

        var targets = new List<string>();

        foreach (var name in body.MemberNames())
        {
            var member = body.Member(name);

            switch (name)
            {
                case ValuesMember:
                {
                    var names = member.MemberNames();

                    if (names.Count == 0)
                    {
                        throw member.Fail("must name at least one value.");
                    }

                    targets.AddRange(names.Select(value => $"{ValuesMember}/{value}"));
                    break;
                }

                case IsDisabledMember:
                {
                    if (member.Kind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        throw member.Fail("must be true or false.");
                    }

                    targets.Add(name);
                    break;
                }

                default:
                {
                    if (member.Kind is not (JsonValueKind.String or JsonValueKind.Null))
                    {
                        throw member.Fail("must be a time as text, or null to clear it.");
                    }

                    targets.Add(name);
                    break;
                }
            }
        }

        return targets.Count > 0 ? targets : throw body.Fail("must change at least one of Values, IsDisabled and ExpiresAt.");
    }

    private static List<string> ReadPairTargets(CatalogNode body)
    {
        body.AllowOnly(ValueMember, ContentTypeMember);

        if (body.Member(ValueMember).Kind != JsonValueKind.String)
        {
            throw body.Member(ValueMember).Fail("must be a text.");
        }

        body.Member(ContentTypeMember).Text();
        return [ValueMember];
    }
}

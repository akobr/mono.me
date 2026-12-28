using System.Collections.Frozen;

using ModelContextProtocol.Server;

namespace _42.Platform.Storyteller.Mcp.Tools;

// The tools that may run while the API lets the person's client app write only with a write consent
// (StorytellerToken.ReadOnlyWithoutConsent): the read-only tools, the writes a consent can cover, and the tool that asks
// for one. The API decides each write; this set only leaves out what no consent ever allows. An explicit list, so a new
// write tool stays refused until somebody adds it, as in the API's WriteConsentOperations, which these tools call
// (WriteConsentToolSetTests compares the two).
//
// Not here on purpose: permanent deletes (purge_*), delete_template, delete_schema and restore_key_values (the API records
// nobody for them), protect_key_values and the policy, and everything about machines.
public static class WriteConsentToolSet
{
    public const string RequestWriteAccess = "request_write_access";

    public static readonly FrozenSet<string> Writes = new[]
    {
        "set_annotation",
        "create_annotations",
        "delete_annotation",
        "restore_annotations",
        "set_configuration",
        "replace_configuration",
        "patch_configuration",
        "revert_configuration",
        "delete_configuration",
        "set_schema",
        "revert_schema",
        "set_template",
        "replace_template",
        "patch_template",
        "revert_template",
        "set_key_value",
        "delete_key_value",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static bool Contains(string? name, bool? readOnlyHint)
    {
        return ReadOnlyToolSet.Contains(name, readOnlyHint)
            || (name is not null && (name == RequestWriteAccess || Writes.Contains(name)));
    }

    // The tool a call matched; false when none matched, as in ReadOnlyToolSet.
    public static bool Contains(IMcpServerPrimitive? primitive)
    {
        return primitive is McpServerTool tool && Contains(tool.ProtocolTool.Name, tool.ProtocolTool.Annotations?.ReadOnlyHint);
    }
}

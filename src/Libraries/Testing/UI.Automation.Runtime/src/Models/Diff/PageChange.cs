namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Another page at the end of a step: the addresses of both recordings, and the first step that has the same change
// already, null when this one is the first.
internal sealed record PageChange(ComparedLine Older, ComparedLine Newer, OutputChangeStep? Again = null);

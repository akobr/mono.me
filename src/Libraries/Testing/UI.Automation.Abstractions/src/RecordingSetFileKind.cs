namespace _42.Testing.UI.Automation;

// One kind of file of a recording set: the artifact the recorded test wrote (e.g. timeline.json), the suffix of its name
// in the set (.timeline.json, after the set's base name) and how a system labels it (timeline).
public sealed record RecordingSetFileKind(string Artifact, string Suffix, string Label);

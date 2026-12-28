namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of MachineTests.Machines_AnnotationRestriction_ShowsKey in MachineTests.json: the key of the responsibility the
// test creates and limits the machine to, and the machine's credential kind.
public sealed record RestrictedMachineModel(string Annotation, string CredentialKind);

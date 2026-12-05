namespace _42.Testing.UI.Automation.Runtime.TUnit;

// A test class that is not part of the reported run: a check of the project itself (e.g. of the tests' narration) that
// links no case. Its tests are left out of the planned tests and their results are not reported, so a run with
// Reporting:UnmappedTests Warn or Fail does not count them.
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class UnreportedAttribute : Attribute;

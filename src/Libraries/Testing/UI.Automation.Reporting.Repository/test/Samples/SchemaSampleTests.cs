namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests.Samples.Tests.Schemas;

// A test class as a suite has one below Tests/Schemas, for RepositoryTest.Of.
[TestCase("SCH-ALL-01")]
public sealed class SchemaSampleTests
{
    public const string TestsNamespace = "_42.Testing.UI.Automation.Reporting.Repository.UnitTests.Samples.Tests";

    [TestCase(491)]
    [TestCase("SCH-TYP-06", System = RepositoryProvider.SystemName)]
    public void Schema_Restore()
    {
    }
}

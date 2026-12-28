namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// The model of the tests of DeletionTests that delete a project (DeletionTests.json): the name of the project that the test
// creates in the target's organization and deletes. The key a deletion asks for is <organization>.<name>.
public sealed record DeletedProjectModel(string Project);

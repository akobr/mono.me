namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingSchemaTests.Schemas_NewSchemaDialog_OpensDescendantTypeEditor in ModelingSchemaTests.json: the
// unit of execution the test creates, below which no type descends; its responsibility, below which four types do; and
// the code of the type whose schema below the responsibility the test creates, one of these four.
public sealed record DescendantSchemaModel(string UnitOfExecution, string Responsibility, string Type);

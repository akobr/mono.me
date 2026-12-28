namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationEditTests.Configurations_SyntaxError_BlocksSaveAndFormatSwitch in ConfigurationEditTests.json:
// the responsibility, a text that is no JSON, and a valid document with an integer beyond 2^53, a text because a reader of
// the model could round the number.
public sealed record SyntaxErrorModel(string Annotation, string Incomplete, string BigNumber);

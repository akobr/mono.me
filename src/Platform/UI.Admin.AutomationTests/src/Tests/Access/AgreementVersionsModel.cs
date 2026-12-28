namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of SignInTests.Agreements_NewVersions_AskedOnceAndListed in SignInTests.json: the new versions of the
// Customer License Agreement and the Data Processing Agreement that the mock publishes, over its 0.1 of both.
public sealed record AgreementVersionsModel(string CustomerLicense, string DataProcessing);

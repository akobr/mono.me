namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of the tests whose case creates a new project and only looks at it as its only Owner: MemberTests.
// Members_OnlyOwner_CannotBeDemotedOrRemoved and Members_OnlyOwner_CannotLeave in MemberTests.json. The name of the project.
public sealed record DisposableProjectModel(string Project);

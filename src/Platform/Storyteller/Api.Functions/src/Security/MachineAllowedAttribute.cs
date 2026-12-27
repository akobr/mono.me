namespace _42.Platform.Storyteller.Api.Security;

// A machine may call the function. Without this mark the API refuses every machine before the function runs
// (MachineAllowListMiddleware), so a new function is closed to machines until somebody decides otherwise. The mark grants
// nothing: the handler still checks the machine's project, credential policy, annotation restriction and scopes
// (CheckAccessTo*Async), and refuses a mode of the function that is for users only (GetViews with discover=true,
// DeleteKeyValue with permanent=true). An anonymous function has the mark too: a client may send its credentials to it.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class MachineAllowedAttribute : Attribute;

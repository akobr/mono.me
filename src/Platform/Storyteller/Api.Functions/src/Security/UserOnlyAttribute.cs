namespace _42.Platform.Storyteller.Api.Security;

// The function is for users only: MachineAllowListMiddleware refuses every machine with 403 AccessDenied, whatever its
// credentials carry, before the function runs. A function that says it in its own words gives the text here and to the
// EnsureUser of its handler, from one constant. The handler keeps EnsureUser or CheckUserAccessTo*Async: they also check
// that the token acts for a user, and are the second line for machines.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class UserOnlyAttribute(string machineMessage = UserOnlyAttribute.DefaultMachineMessage) : Attribute
{
    public const string DefaultMachineMessage = "Only users may call this operation; machines cannot.";

    // What a machine is told.
    public string MachineMessage { get; } = machineMessage;
}

namespace _42.Platform.Storyteller.Accessing;

// What a check of a change of the machine kinds saw: the stored policy (an empty one while none is stored) and the
// choice of the machines that get secrets, null when the check didn't depend on it. Both are stored on the project's access point, so a write can hold to both.
public sealed record MachineAuthenticationPrecondition(MachineAuthenticationPolicy Policy, IReadOnlyList<SecretDeliveryKind>? SecretDeliveryKinds = null);

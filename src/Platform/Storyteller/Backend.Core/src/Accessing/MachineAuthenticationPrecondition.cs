namespace _42.Platform.Storyteller.Accessing;

// What a check of a change of the machine kinds saw: the stored policy (an empty one while none is stored) and which
// machines get the secrets of the project. Both are stored on the project's access point, so a write can hold to both.
public sealed record MachineAuthenticationPrecondition(MachineAuthenticationPolicy Policy, IReadOnlyList<SecretDeliveryKind> SecretDeliveryKinds);

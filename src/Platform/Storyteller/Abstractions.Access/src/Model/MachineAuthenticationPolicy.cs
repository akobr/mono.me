using System.Collections.Generic;

namespace _42.Platform.Storyteller;

public record MachineAuthenticationPolicy
{
    // The kinds the machines of the project may use. Null or empty: only CredentialKind,
    // as in policies stored before a project could enable several kinds.
    public IReadOnlyList<MachineCredentialKind>? EnabledCredentialKinds { get; init; }

    // The default kind: preselected for a new machine and used when a create request names none.
    public MachineCredentialKind? CredentialKind { get; init; }

    // Never stored: the kinds the project enabled that the deployment has turned off now. Their machines can't sign in, and
    // they are back once the deployment offers them again; a new policy keeps them. A client that sends them back keeps
    // them also when they are offered again since its read.
    public IReadOnlyList<MachineCredentialKind>? TurnedOffCredentialKinds { get; init; }

    // The default certificate lifetime of new machines. Null: MachineAuth:CertificateLifetimeDays.
    public int? CertificateLifetimeDays { get; init; }
}

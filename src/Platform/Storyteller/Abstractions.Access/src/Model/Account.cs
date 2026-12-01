using System.Collections.Generic;

namespace _42.Platform.Storyteller;

public record class Account : IAccount
{
    public required string Id { get; init; }

    public required string UserName { get; init; }

    public required string Name { get; init; }

    public required IReadOnlyDictionary<string, AccountRole> AccessMap { get; init; }

    // The agreements the account accepted, oldest first; empty when it accepted none. A change of the documents adds an
    // entry, nothing is removed.
    public IReadOnlyList<AgreementAcceptance> Agreements { get; init; } = [];

    // Business or Consumer (AgreementSignUps): the capacity of the latest acceptance, null when the account accepted none.
    // Computed from Agreements when the account is read, never stored: the list stays the only source.
    public string? SignedUpAs { get; init; }
}

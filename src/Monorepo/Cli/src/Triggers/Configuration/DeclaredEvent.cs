using System.Collections.Generic;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Configuration;

/// <summary>
/// An event of an item, by its own declaration or by the one of its type.
/// </summary>
/// <param name="Item">The item that declares the event, and for which it runs.</param>
/// <param name="Declaration">The declaration.</param>
/// <param name="CoveredItems">The items whose change starts the event, in ordinal order; the item itself is one of them.</param>
internal sealed record DeclaredEvent(RepositoryItem Item, EventDeclaration Declaration, IReadOnlyList<string> CoveredItems);

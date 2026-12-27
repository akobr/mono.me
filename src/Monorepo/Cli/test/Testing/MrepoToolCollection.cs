using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Testing;

/// <summary>
/// The tests that run the tool, one at a time, because the tool keeps the root of its repository in a static field.
/// </summary>
[CollectionDefinition(nameof(MrepoToolCollection), DisableParallelization = true)]
public class MrepoToolCollection;

using System.Collections.Concurrent;
using System.IO.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// Who reaches a declaration: the sources of the admin UI tests (RecordingSelector.SourceFolders) compiled in memory, with
// an edge from each declaration (SourceDeclarations, whose keys are the graph's nodes) to what it uses:
// - the declaration of every symbol that a name, an object creation, an index access (also ?[) or a constructor call
//   binds to, all candidates of an ambiguous one;
// - its own type, so a change of a type's header concerns every member;
// - from a base member to each override and from an interface member to each implementation, as a test that calls the
//   declared member runs the other one;
// - from a type to its members that override or implement a member declared outside the sources (CleanUpAsync,
//   RequiredUser, a fixture's SetUpAsync) and to its hooks ([Before(…)], [After(…)]): the framework calls them, and no
//   source does;
// - from a name that binds to nothing (but nameof) to every declaration of that simple name, so a gap selects too much,
//   never too little; Unbound lists them.
// The compilation is all sources plus one tree of the global usings that the SDK, TUnit and the project file add, with
// the assemblies of the test process as references (TRUSTED_PLATFORM_ASSEMBLIES) but 42.Platform.*, whose sources are in
// it: no build evaluation and no restore, the same under dotnet run and dotnet test. Nothing is emitted, so errors of the
// compilation do not matter. The graph does not see code that only the session runs (the sign-in flow, the target check,
// a call through reflection), and a member that only the compiler calls without a name in the source: Deconstruct, the
// Add of a collection initializer, a GetEnumerator or GetAwaiter without an interface, a method behind the query syntax;
// the sources declare none that is used so.
public sealed class SourceGraph
{
    // The global usings of the project's build (obj/*.GlobalUsings.g.cs): the SDK's implicit usings, TUnit's and the
    // project file's <Using>. A name of the sources that binds to nothing because one is missing shows in Unbound.
    internal const string GlobalUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using TUnit.Assertions;
        global using TUnit.Assertions.Extensions;
        global using TUnit.Core;
        global using _42.Platform.Automation.Shared;
        global using _42.Platform.UI.Admin.Automation;
        global using static TUnit.Core.HookType;
        """;

    private static readonly IPath Paths = new FileSystem().Path;

    private static readonly Lazy<IReadOnlyList<MetadataReference>> References = new(LoadReferences, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly IReadOnlyDictionary<string, HashSet<string>> users;

    private SourceGraph(IReadOnlyDictionary<string, HashSet<string>> users, IReadOnlyList<string> unbound)
    {
        this.users = users;
        Unbound = unbound;
    }

    // "<path>:<line> <name>" of each name that binds to no symbol, in ordinal order.
    public IReadOnlyList<string> Unbound { get; }

    // sources: path relative to the repository -> text, of SourceFolders. Throws InvalidOperationException when the
    // process has no list of its assemblies.
    public static SourceGraph Build(IReadOnlyDictionary<string, string> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var references = References.Value;
        var trees = sources.AsParallel().AsOrdered().Select(source => CSharpSyntaxTree.ParseText(source.Value, path: source.Key)).ToList();
        var compilation = CSharpCompilation.Create(
            "sources",
            [.. trees, CSharpSyntaxTree.ParseText(GlobalUsings, path: "GlobalUsings.cs")],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var edges = new ConcurrentBag<(string From, string To)>();
        var unbound = new ConcurrentBag<(string From, string Name, string Where)>();
        Parallel.ForEach(trees, tree => Read(compilation.GetSemanticModel(tree), tree, edges, unbound));

        var nodes = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (from, to) in edges)
        {
            Set(nodes, from).Add(to);
            Set(nodes, to);
        }

        // A name that binds to nothing uses every declaration of that simple name.
        var bySimpleName = nodes.Keys.ToLookup(key => key[(key.LastIndexOf('.') + 1)..], StringComparer.Ordinal);
        foreach (var (from, name, _) in unbound)
        {
            Set(nodes, from).UnionWith(bySimpleName[name]);
        }

        var users = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (from, targets) in nodes)
        {
            foreach (var target in targets.Where(target => target != from))
            {
                Set(users, target).Add(from);
            }
        }

        return new SourceGraph(users, [.. unbound.Select(item => item.Where).Distinct().Order(StringComparer.Ordinal)]);
    }

    // The key and every declaration that reaches it, directly or through others; tests too.
    public IReadOnlySet<string> UsersOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var seen = new HashSet<string>(StringComparer.Ordinal) { key };
        var queue = new Queue<string>([key]);
        while (queue.TryDequeue(out var current))
        {
            if (users.TryGetValue(current, out var direct))
            {
                foreach (var user in direct.Where(seen.Add))
                {
                    queue.Enqueue(user);
                }
            }
        }

        return seen;
    }

    private static void Read(SemanticModel model, SyntaxTree tree, ConcurrentBag<(string From, string To)> edges, ConcurrentBag<(string From, string Name, string Where)> unbound)
    {
        var root = tree.GetRoot();
        foreach (var (key, part) in SourceDeclarations.Of(root))
        {
            edges.Add((key, key));
            if (part is MemberDeclarationSyntax and not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
                && SourceDeclarations.KeyOf(part.Parent) is { } type && type != key)
            {
                edges.Add((key, type));
            }

            foreach (var node in part.DescendantNodesAndSelf(SourceDeclarations.Counts))
            {
                if (node is not (SimpleNameSyntax or BaseObjectCreationExpressionSyntax or ElementAccessExpressionSyntax or ElementBindingExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax))
                {
                    continue;
                }

                var info = model.GetSymbolInfo(node);
                var symbols = info.Symbol is { } symbol ? [symbol] : info.CandidateSymbols;
                foreach (var target in symbols.SelectMany(KeysOf))
                {
                    edges.Add((key, target));
                }

                if (symbols.IsEmpty && node is SimpleNameSyntax { Identifier.ValueText: not "nameof" and var name })
                {
                    var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    unbound.Add((key, name, $"{tree.FilePath}:{line} {name}"));
                }
            }
        }

        foreach (var declaration in root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(declaration => declaration is not ExtensionBlockDeclarationSyntax))
        {
            if (model.GetDeclaredSymbol(declaration) is not INamedTypeSymbol type)
            {
                continue;
            }

            foreach (var member in type.GetMembers())
            {
                var overridden = member switch
                {
                    IMethodSymbol method => (ISymbol?)method.OverriddenMethod,
                    IPropertySymbol property => property.OverriddenProperty,
                    IEventSymbol @event => @event.OverriddenEvent,
                    _ => null,
                };

                if (overridden is not null)
                {
                    Link(edges, type, overridden, member);
                }

                if (member is IMethodSymbol hook && hook.GetAttributes().Any(attribute => IsHook(attribute.AttributeClass)))
                {
                    Link(edges, type, type, hook);
                }
            }

            foreach (var contract in type.AllInterfaces.SelectMany(contract => contract.GetMembers()))
            {
                if (type.FindImplementationForInterfaceMember(contract) is { } implementation)
                {
                    Link(edges, type, contract, implementation);
                }
            }
        }
    }

    // From the declared member to the member that the framework or a caller runs instead; a member declared outside the
    // sources has no node, so the type links to it.
    private static void Link(ConcurrentBag<(string From, string To)> edges, INamedTypeSymbol type, ISymbol declared, ISymbol runs)
    {
        var from = KeysOf(declared).ToList();
        if (from.Count == 0)
        {
            from = [.. KeysOf(type)];
        }

        foreach (var source in from)
        {
            foreach (var target in KeysOf(runs).Where(target => target != source))
            {
                edges.Add((source, target));
            }
        }
    }

    // The keys of the declarations of a symbol of the sources; none for a symbol of an assembly, a local or a parameter.
    private static IEnumerable<string> KeysOf(ISymbol symbol)
    {
        symbol = symbol.OriginalDefinition;
        if (symbol is IMethodSymbol { ReducedFrom: { } reduced })
        {
            symbol = reduced.OriginalDefinition;
        }

        if (symbol.Kind is SymbolKind.Namespace or SymbolKind.Local or SymbolKind.RangeVariable or SymbolKind.Label or SymbolKind.TypeParameter or SymbolKind.Parameter or SymbolKind.Discard)
        {
            return [];
        }

        var declared = symbol.DeclaringSyntaxReferences;
        if (declared.IsEmpty && symbol is IMethodSymbol { MethodKind: MethodKind.Constructor })
        {
            declared = symbol.ContainingType.DeclaringSyntaxReferences;
        }

        return declared.Select(reference => SourceDeclarations.KeyOf(reference.GetSyntax())).OfType<string>().Distinct(StringComparer.Ordinal);
    }

    // [Before(…)], [After(…)], [BeforeEvery(…)] and [AfterEvery(…)]: TUnit's hooks derive from TUnit.Core.HookAttribute.
    private static bool IsHook(INamedTypeSymbol? attribute)
    {
        for (var type = attribute; type is not null; type = type.BaseType)
        {
            if (type is { Name: "HookAttribute", ContainingNamespace: { Name: "Core", ContainingNamespace.Name: "TUnit" } })
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<string> Set(Dictionary<string, HashSet<string>> map, string key)
    {
        if (!map.TryGetValue(key, out var set))
        {
            map[key] = set = new HashSet<string>(StringComparer.Ordinal);
        }

        return set;
    }

    // The assemblies of the test process, without those whose sources the graph compiles (42.Platform.*).
    private static IReadOnlyList<MetadataReference> LoadReferences()
    {
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is not string assemblies || assemblies.Length == 0)
        {
            throw new InvalidOperationException("The process has no list of its assemblies (TRUSTED_PLATFORM_ASSEMBLIES), which the source graph compiles against; run it as the test assembly, with dotnet test or dotnet run.");
        }

        var references = assemblies.Split(Paths.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => !Paths.GetFileName(path).StartsWith("42.Platform.", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));
        return [.. references];
    }
}

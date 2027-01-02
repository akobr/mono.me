using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using _42.Crumble.SourceGenerator.Flow;
using _42.Crumble.SourceGenerator.UnitTests;
using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.TickerQ.UnitTests;

/// <summary>What the generator writes for TickerQ, and what it reports only there.</summary>
public class JobGeneratorTests
{
    private const string Path = "C:/crumbs/Crumbs.cs";

    private static readonly CSharpParseOptions ParseOptions = new CSharpParseOptions(LanguageVersion.Latest)
        .WithFeatures([new("InterceptorsNamespaces", FlowInterceptorEmitter.Namespace)]);

    private static readonly ImmutableArray<MetadataReference> References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(System.IO.Path.PathSeparator)
            .Select(static path => MetadataReference.CreateFromFile(path)),
    ];

    [Fact]
    public void Each_form_of_a_crumb_compiles()
    {
        var (sources, diagnostics) = Generate("""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using _42.Crumble;

            namespace Shop;

            public record Order(string Number);

            public class Orders
            {
                [Crumb] public void Clean() { }
                [Crumb] public Task CleanAsync() => Task.CompletedTask;
                [Crumb] public int Count() => 1;
                [Crumb] public Task<List<Order>> List() => Task.FromResult(new List<Order>());
                [Crumb] public void Send(Order order) { }
                [Crumb] public ValueTask SendAsync(Order order) => default;
                [Crumb(IsSingleAndSynchronized = true)] public Task<Order?> Change(Order? order) => Task.FromResult(order);
                [Crumb] [TimeEvent("0 * * * *")] public Task Hourly(System.DateTime due) => Task.CompletedTask;
                [Crumb(Key = "my \"key\"")] public int? Find(int? number) => number;
            }

            public class Caller(IFlowClient flow, IOrdersExecutor orders, Orders crumbs)
            {
                public async Task Call()
                {
                    await flow.ExecuteCrumbAsync(crumbs.Clean);
                    await orders.Change(new Order("1"));
                }
            }
            """);

        diagnostics.ShouldBeEmpty();
        var registrations = sources["TickerQCrumbRegistrations.g.cs"];
        registrations.Split('\n').Count(static line => line.Contains("@this.RegisterCrumb(", StringComparison.Ordinal)).ShouldBe(9);
        registrations.ShouldContain("""@this.RegisterCrumb("my \"key\"", """);

        var crumbs = string.Join('\n', sources.Values);
        crumbs.ShouldContain("TickerQCrumb.CreateWithOutput<Order?, Order?>(Run, isSingleAndSynchronized: true)");
        crumbs.ShouldContain("TickerQCrumb.Create(Run, isSingleAndSynchronized: false)");
        crumbs.ShouldNotContain("Orleans");
    }

    [Theory]
    [InlineData("Task Crumb(Action input)", "System.Action")]
    [InlineData("Task Crumb(List<Func<int>> input)", "System.Func<int>")]
    [InlineData("Task Crumb(Type[] input)", "System.Type")]
    [InlineData("Task Crumb(int[,] input)", "int[*,*]")]
    [InlineData("Task Crumb(System.Text.StringBuilder input)", "System.Text.StringBuilder")]
    [InlineData("Task Crumb(MemoryStream input)", "System.IO.MemoryStream")]
    [InlineData("Task Crumb(CancellationToken input)", "System.Threading.CancellationToken")]
    [InlineData("Task Crumb(IServiceProvider input)", "System.IServiceProvider")]
    [InlineData("Task Crumb(nint input)", "nint")]
    [InlineData("Task<IAsyncEnumerable<int>> Crumb()", "System.Collections.Generic.IAsyncEnumerable<int>")]
    [InlineData("IAsyncEnumerable<int> Crumb()", "System.Collections.Generic.IAsyncEnumerable<int>")]
    public void A_type_that_cannot_be_JSON_is_a_warning(string method, string type)
    {
        var (_, diagnostics) = Generate(Crumb(method));

        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("CRUMB0016");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Warning);
        diagnostic.GetMessage().ShouldContain($"'{type}'");
    }

    [Theory]
    [InlineData("Task<Dictionary<string, List<int>>> Crumb(DateTime? input)")]
    [InlineData("Task<IReadOnlyList<Uri>> Crumb((int Number, string Name) input)")]
    [InlineData("Task<object> Crumb(byte[] input)")]
    [InlineData("Task<int[][]> Crumb()")]
    public void Any_other_type_is_not(string method) => Generate(Crumb(method)).Diagnostics.ShouldBeEmpty();

    [Fact]
    public void The_rule_has_an_id_of_its_own()
    {
        typeof(CrumbDiagnostics).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(static field => field.GetValue(null))
            .OfType<DiagnosticDescriptor>()
            .Select(static rule => rule.Id)
            .ShouldNotContain(TickerQDiagnostics.NoJson.Id);
    }

    private static string Crumb(string method) => $$"""
        using System;
        using System.Collections.Generic;
        using System.IO;
        using System.Threading;
        using System.Threading.Tasks;
        using _42.Crumble;

        public class Crumbs
        {
            [Crumb] public {{method}} => throw new NotSupportedException();
        }
        """;

    /// <summary>Gives what the generator wrote, and everything that it or the compiler reports of it or of the crumbs.</summary>
    private static (IReadOnlyDictionary<string, string> Sources, IReadOnlyList<Diagnostic> Diagnostics) Generate(string source)
    {
        var compilation = CSharpCompilation.Create(
            "Crumbs",
            [CSharpSyntaxTree.ParseText(source, ParseOptions, Path, Encoding.UTF8)],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        // the targets file of the package passes the sources as additional files too
        var driver = CSharpGeneratorDriver.Create([new JobSourceGenerator().AsSourceGenerator()], [new InMemoryText(Path, source)], ParseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var reported);

        var diagnostics = reported
            .Concat(output.GetDiagnostics().Where(static diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning))
            .ToList();
        var sources = driver.GetRunResult().Results.Single().GeneratedSources
            .ToDictionary(static file => file.HintName, static file => file.SourceText.ToString());

        return (sources, diagnostics);
    }
}

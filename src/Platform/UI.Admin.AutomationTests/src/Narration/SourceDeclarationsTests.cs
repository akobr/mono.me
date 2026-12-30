using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The declarations of the recording selector (SourceDeclarations) on sources written here: their keys, and which edits
// change one. Plain TUnit tests, no target.
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class SourceDeclarationsTests
{
    private const string Page = """
        namespace Sample.Pages;

        [Area("pages")]
        public sealed partial class Page<T> : PageBase, IPage where T : class
        {
            private readonly string first = "a", second = "b";

            public Page(int timeout) : base(timeout) { }

            ~Page() { }

            public static Page<T> operator +(Page<T> left, Page<T> right) => left;

            public static implicit operator string(Page<T> page) => "page";

            public string Name { get; set; } = "";

            public event EventHandler? Changed;

            public event EventHandler Custom { add { } remove { } }

            public int this[int index] => index;

            public Task OpenAsync() => Task.CompletedTask;

            public Task OpenAsync(string path) => Task.CompletedTask;

            public string @default => "x";

            public sealed class Inner : PageBase { public void Run() { } }

            public enum Kind { One, Two }

            public delegate void Handler();
        }

        public static class PageExtensions
        {
            extension(Page<string> page)
            {
                public Task CloseAsync() => Task.CompletedTask;

                public bool IsOpen => true;
            }

            public static Task ReloadAsync(this Page<string> page) => Task.CompletedTask;
        }
        """;

    [Test]
    public async Task Keys_FollowTheTable()
    {
        var keys = SourceDeclarations.Hashes([Page]).Keys.Order(StringComparer.Ordinal);

        await Assert.That(keys).IsEquivalentTo(new[]
        {
            "Page",
            "Page.Changed",
            "Page.Custom",
            "Page.Handler",
            "Page.Inner",
            "Page.Inner.Run",
            "Page.Kind",
            "Page.Name",
            "Page.OpenAsync",
            "Page.default",
            "Page.first",
            "Page.second",
            "Page.this[]",
            "PageExtensions",
            "PageExtensions.CloseAsync",
            "PageExtensions.IsOpen",
            "PageExtensions.ReloadAsync",
        });
    }

    // Each variable of a field has its key, and the field's declaration is the part of each.
    [Test]
    public async Task AField_NamesEachVariable()
    {
        const string before = "public sealed class Page { private readonly string first = \"a\", second = \"b\"; }";
        const string after = "public sealed class Page { private readonly string first = \"a\", second = \"c\"; }";

        await Assert.That(SourceDeclarations.Hashes([before]).Keys).IsEquivalentTo(["Page.first", "Page.second"]);
        await Assert.That(SourceDeclarations.Changed([before], [after])).IsEquivalentTo(["Page.first", "Page.second"]);
    }

    // An escaped name is the name a use binds to: Page.@default is "Page.default".
    [Test]
    public async Task AnEscapedName_IsItsValue()
    {
        var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("public sealed class Page { public string @default => \"x\"; }").GetRoot();

        await Assert.That(SourceDeclarations.Of(root).Select(declaration => declaration.Key).Distinct()).IsEquivalentTo(["Page.default"]);
    }

    // A move to another file, a new namespace, another access modifier, another order of the members and of the files,
    // comments, layout, and another line end in a literal over several lines change nothing.
    [Test]
    public async Task MovesAndLayout_ChangeNothing()
    {
        const string before = """
            namespace Sample.Pages;

            public sealed partial class Page : PageBase
            {
                private const string Title = "Title";

                public Task OpenAsync() => Task.CompletedTask;

                public string Text => @"line one
            line two";
            }
            """;
        const string otherNamespace = """
            namespace Sample.Shared.Pages
            {
                // Moved into the shared project, so public.
                public sealed partial class Page : PageBase
                {
                    public string Text => @"line one
            line two";
                }
            }
            """;
        const string otherFile = """
            namespace Sample.Shared.Pages;

            public sealed partial class Page
            {
                public Task OpenAsync()
                    => Task.CompletedTask;

                internal const string Title = "Title";
            }
            """;
        const string raw = """"
            public sealed class Report
            {
                public string Text => """
                    line one
                    line two
                    """;
            }
            """";

        await Assert.That(SourceDeclarations.Changed([before], [otherFile, otherNamespace])).IsEmpty();
        await Assert.That(SourceDeclarations.Changed([before], [before.ReplaceLineEndings("\r\n")])).IsEmpty();
        await Assert.That(SourceDeclarations.Changed([raw.ReplaceLineEndings("\n")], [raw.ReplaceLineEndings("\r\n")])).IsEmpty();
        await Assert.That(SourceDeclarations.Changed([before, raw], [raw, before])).IsEmpty();
    }

    // [NoInputModel("…")] is no part of a declaration: neither the attribute nor another reason changes one, also beside
    // another attribute in one pair of brackets, or with its namespace; another attribute does.
    [Test]
    public async Task NoInputModel_ChangesNothing()
    {
        const string plain = "public sealed class SampleTests { [Test] [TestCase(1)] public Task Looks() => Task.CompletedTask; }";
        var reasoned = plain.Replace("[TestCase(1)]", "[TestCase(1)] [NoInputModel(\"It only looks.\")]", StringComparison.Ordinal);
        var reworded = reasoned.Replace("It only looks.", "It only opens a page.", StringComparison.Ordinal);
        var other = plain.Replace("[TestCase(1)]", "[TestCase(1)] [DesktopOnly]", StringComparison.Ordinal);

        await Assert.That(SourceDeclarations.Changed([plain], [reasoned])).IsEmpty();
        await Assert.That(SourceDeclarations.Changed([reasoned], [reworded])).IsEmpty();
        foreach (var attributes in new[] { "[TestCase(1), NoInputModel(\"It only looks.\")]", "[NoInputModel(\"It only looks.\"), TestCase(1)]", "[TestCase(1)] [Suite.NoInputModelAttribute(\"It only looks.\")]" })
        {
            await Assert.That(SourceDeclarations.Changed([plain], [plain.Replace("[TestCase(1)]", attributes, StringComparison.Ordinal)])).IsEmpty();
        }

        // The comma between the others stays where it is.
        var pair = plain.Replace("[TestCase(1)]", "[TestCase(1), DesktopOnly]", StringComparison.Ordinal);
        foreach (var attributes in new[] { "[NoInputModel(\"It only looks.\"), TestCase(1), DesktopOnly]", "[TestCase(1), NoInputModel(\"It only looks.\"), DesktopOnly]", "[TestCase(1), DesktopOnly, NoInputModel(\"It only looks.\")]" })
        {
            await Assert.That(SourceDeclarations.Changed([pair], [plain.Replace("[TestCase(1)]", attributes, StringComparison.Ordinal)])).IsEmpty();
        }

        await Assert.That(SourceDeclarations.Changed([plain], [other])).IsEquivalentTo(["SampleTests.Looks"]);
    }

    // A changed overload changes the key of all overloads; a changed base list and an enum member change the type.
    [Test]
    public async Task AnOverload_ABaseListAndAnEnumMember_ChangeTheirKey()
    {
        var overload = Page.Replace("OpenAsync(string path)", "OpenAsync(string path, int timeout)", StringComparison.Ordinal);
        var baseList = Page.Replace(": PageBase, IPage where", ": PageBase, IPage, IDisposable where", StringComparison.Ordinal);
        var member = Page.Replace("{ One, Two }", "{ One, Two, Three }", StringComparison.Ordinal);
        var removed = Page.Replace("public Task OpenAsync() => Task.CompletedTask;", string.Empty, StringComparison.Ordinal)
            .Replace("public Task OpenAsync(string path) => Task.CompletedTask;", string.Empty, StringComparison.Ordinal);
        var sealedOnly = Page.Replace("public sealed partial class Page<T>", "public partial class Page<T>", StringComparison.Ordinal);

        await Assert.That(SourceDeclarations.Changed([Page], [overload])).IsEquivalentTo(["Page.OpenAsync"]);
        await Assert.That(SourceDeclarations.Changed([Page], [baseList])).IsEquivalentTo(["Page"]);
        await Assert.That(SourceDeclarations.Changed([Page], [member])).IsEquivalentTo(["Page.Kind"]);
        await Assert.That(SourceDeclarations.Changed([Page], [removed])).IsEquivalentTo(["Page.OpenAsync"]);
        await Assert.That(SourceDeclarations.Changed([Page], [sealedOnly])).IsEmpty();
        await Assert.That(SourceDeclarations.Changed([], [Page]).Count).IsEqualTo(SourceDeclarations.Hashes([Page]).Count);
    }

    // A constructor, an operator and the receiver of an extension block are the declarations of their types.
    [Test]
    public async Task AConstructorAndAReceiver_AreTheirTypes()
    {
        var constructor = Page.Replace(": base(timeout) { }", ": base(timeout * 2) { }", StringComparison.Ordinal);
        var receiver = Page.Replace("extension(Page<string> page)", "extension(Page<object> page)", StringComparison.Ordinal);

        await Assert.That(SourceDeclarations.Changed([Page], [constructor])).IsEquivalentTo(["Page"]);
        await Assert.That(SourceDeclarations.Changed([Page], [receiver])).IsEquivalentTo(["PageExtensions"]);
    }
}

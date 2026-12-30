using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Output;

public sealed partial class TriggerHistoryPageTests : IDisposable
{
    private readonly HistorySandbox _shop = new();

    public void Dispose()
    {
        _shop.Dispose();
    }

    [Fact]
    public void ThePageAllowsOnlyItsOwnScriptAndStyle()
    {
        _shop.CommitShop();
        var page = CreatePage();

        // As a browser hashes them: the text between the tags.
        var script = Hash(ScriptRegex().Matches(page).Single().Groups[1].Value);
        var style = Hash(StyleRegex().Matches(page).Single().Groups[1].Value);

        page.ShouldContain(
            $"<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src '{script}'; style-src '{style}'; base-uri 'none'; form-action 'none'\">");
        page.ShouldNotContain("<!--");
    }

    [Fact]
    public void ItIsTheSameWhereverTheToolWasBuilt()
    {
        _shop.CommitShop();
        _shop.Change("fix: 1", "src/Shop/Core/a.cs");
        var page = CreatePage();

        // Git checks the files of the page out with CRLF on Windows, and a hash of them would then fit nothing.
        var windows = TriggerHistoryPage.Create(_shop.Replay(), "1.2.3", name => ReadPageFile(name).ReplaceLineEndings("\r\n"));
        var linux = TriggerHistoryPage.Create(_shop.Replay(), "1.2.3", name => ReadPageFile(name).ReplaceLineEndings("\n"));

        windows.ShouldBe(page);
        linux.ShouldBe(page);
        page.ShouldNotContain('\r');
        page.ShouldNotContain(Path.GetFileName(Path.GetDirectoryName(_shop.Git.Path)!));
    }

    [Fact]
    public void ItLoadsNothing()
    {
        _shop.CommitShop();
        var page = CreatePage();

        page.ShouldNotContain("://");
        page.ShouldNotContain("url(");
        page.ShouldNotContain("@import");
        page.ShouldNotContain(" src=");
        page.ShouldNotContain("<link");
        page.ShouldNotContain("<form");
    }

    [Theory]
    [InlineData("innerHTML")]
    [InlineData("outerHTML")]
    [InlineData("insertAdjacentHTML")]
    [InlineData("setHTML")]
    [InlineData("createContextualFragment")]
    [InlineData("DOMParser")]
    [InlineData("document.write")]
    [InlineData("srcdoc")]
    [InlineData("eval(")]
    [InlineData("Function(")]
    [InlineData("import(")]
    [InlineData("location")]
    [InlineData("href")]
    public void TheScriptNeverReadsATextAsHtmlOrCode(string name)
    {
        ReadPageFile("timeline.js").ShouldNotContain(name, Case.Sensitive);
    }

    [Fact]
    public void ATextCannotEndTheData()
    {
        const string TEXT = "</script><script>alert(1)</script><!--script--><!--data--> & ' \"";
        _shop.CommitShop();
        _shop.Git.Commit($"fix: {TEXT}", ("src/Shop/Core/a.cs", "1"));

        var page = CreatePage();

        DataRegex().Matches(page).Single().Groups[1].Value.ShouldNotContain('<');
        page.ShouldNotContain("alert(1)</script>");
        GetData(page).GetProperty("steps")[0].GetProperty("title").GetString().ShouldBe($"fix: {TEXT}");
    }

    [Fact]
    public void ATextCannotTurnTheRestOfALine()
    {
        _shop.CommitShop();
        _shop.Git.Commit("fix: \u202Etxt.exe\u2066 \u001b[31m", ("src/Shop/Core/\u202Ea.cs", "1"));

        var step = GetData(CreatePage()).GetProperty("steps")[0];

        step.GetProperty("title").GetString().ShouldBe("fix: \\u202Etxt.exe\\u2066 \\u001B[31m");
        step.GetProperty("files")[0].GetString().ShouldBe("src/Shop/Core/\\u202Ea.cs");
    }

    [Fact]
    public void TwoItemsStayTwo()
    {
        // The script finds them by their paths, and only one of them changed.
        _shop.CommitShop();
        _shop.Git.Commit("feat: add", ("src/Shop/ A/A.csproj", Projects.Referencing()), ("src/Shop/\u202EA/A.csproj", Projects.Referencing()));
        _shop.Change("fix: 1", "src/Shop/\u202EA/a.cs");

        var data = GetData(CreatePage());
        var step = data.GetProperty("steps")[0];

        GetList(data, step.GetProperty("map")).Where(path => path.EndsWith('A')).ShouldBe(["src/Shop/ A", "src/Shop/\\u202EA"]);
        step.GetProperty("items").EnumerateArray().Single().GetProperty("path").GetString().ShouldBe("src/Shop/\\u202EA");
    }

    [Fact]
    public void TheRepositoryIsTheFirstItem()
    {
        // Every item of the map is in the ones before it, and '-' is smaller than '.'.
        _shop.CommitShop(HistorySandbox.CONFIGURATION.Replace("\"items\": [", "\"items\": [{ \"path\": \"-tools\" },", StringComparison.Ordinal));
        _shop.Change("feat: add tools", "-tools/a.cs");

        var data = GetData(CreatePage());

        GetList(data, data.GetProperty("steps")[0].GetProperty("map"))
            .ShouldBe([".", "-tools", "src/Shop", "src/Shop/Api", "src/Shop/Core", "src/Shop/Web"]);
    }

    [Fact]
    public void AStepHasWhatThePageShows()
    {
        _shop.CommitShop();
        var core = _shop.Change("fix: 1", "src/Shop/Core/a.cs", "src/Shop/Api/readme.md");

        var data = GetData(CreatePage());
        var step = data.GetProperty("steps")[0];
        var started = step.GetProperty("stages")[0].GetProperty("events")[0];
        var id = core.Sha[..7];

        GetTexts(data.GetProperty("about")).ShouldBe(
        [
            "Replayed as pushes to 'main', commit by commit.",
            $"Commits up to {id}: 2 commits, 2 started something.",
            "Written by mrepo 1.2.3.",
        ]);
        data.GetProperty("notice").GetString().ShouldBe(TriggerHistory.NOTICE);
        step.GetProperty("id").GetString().ShouldBe(core.Sha);
        step.GetProperty("summary").GetString().ShouldBe("2 changed files, 2 affected items.");
        step.TryGetProperty("written", out _).ShouldBeFalse();
        GetTexts(step.GetProperty("types")).ShouldBe(["fix"]);
        step.GetProperty("commits").GetArrayLength().ShouldBe(0);
        GetTexts(step.GetProperty("files")).ShouldBe(["src/Shop/Api/readme.md", "src/Shop/Core/a.cs"]);
        GetTexts(step.GetProperty("ignored")).ShouldBe(["src/Shop/Api/readme.md"]);

        started.GetProperty("event").GetString().ShouldBe("verify");
        GetTexts(started.GetProperty("affected")).ShouldBe(["src/Shop/Core", "src/Shop/Web"]);
        GetList(data, started.GetProperty("covered")).ShouldBe(["src/Shop", "src/Shop/Api", "src/Shop/Core", "src/Shop/Web"]);
        GetList(data, step.GetProperty("map")).ShouldBe([".", "src/Shop", "src/Shop/Api", "src/Shop/Core", "src/Shop/Web"]);

        GetItems(data, step).ShouldBe(
        [
            $"src/Shop/Core changed: src/Shop/Core/a.cs changed in {id} \"fix: 1\"",
            $"src/Shop/Web uses: src/Shop/Web/Web.csproj uses src/Shop/Core; src/Shop/Core/a.cs changed in {id} \"fix: 1\"",
        ]);
    }

    [Fact]
    public void AMarkSaysWhyAnItemIsAffected()
    {
        _shop.CommitShop();
        _shop.Change("build: a package", "mrepo.json.txt");
        _shop.Git.Commit("build: the configuration", ("mrepo.json", HistorySandbox.CONFIGURATION + " "), ("src/Shop/Web/a.cs", "1"));
        _shop.Git.Commit("chore: again\n\nMrepo-Trigger: deploy src/Shop/Api");

        var data = GetData(CreatePage());

        GetMarks(0).ShouldBeEmpty();
        GetTexts(data.GetProperty("steps")[0].GetProperty("asked")).ShouldBe(["src/Shop/Api"]);
        GetMarks(1).ShouldBe([". input", "src/Shop input", "src/Shop/Api input", "src/Shop/Core input", "src/Shop/Web changed"]);
        GetTexts(data.GetProperty("steps")[1].GetProperty("asked")).ShouldBeEmpty();
        GetMarks(3).ShouldBe([". everything", "src/Shop everything", "src/Shop/Api everything", "src/Shop/Core everything", "src/Shop/Web everything"]);

        IEnumerable<string> GetMarks(int step)
        {
            return data.GetProperty("steps")[step].GetProperty("items").EnumerateArray()
                .Select(item => $"{item.GetProperty("path").GetString()} {item.GetProperty("mark").GetString()}");
        }
    }

    [Fact]
    public void AMergeHasItsCommitsAndTheirTypes()
    {
        _shop.CommitShop();
        _shop.Git.Checkout("feat/a", isNew: true);
        _shop.Change("feat: 1", "src/Shop/Core/a.cs");
        _shop.Change("fix: 2", "src/Shop/Core/b.cs");
        _shop.Change("Feat: 3", "src/Shop/Core/c.cs");
        _shop.Git.Checkout("main");
        _shop.Change("docs: 4", "a.md");
        _shop.MergeInto("feat/a");

        var step = GetData(CreatePage()).GetProperty("steps")[0];

        GetTexts(step.GetProperty("types")).ShouldBe(["feat", "fix"], ignoreOrder: true);
        step.GetProperty("commits").GetArrayLength().ShouldBe(4);
    }

    [Theory]
    [InlineData(false, "commit")]
    [InlineData(true, "step")]
    public void ThePageCountsStepsOrCommits(bool asOne, string expected)
    {
        _shop.CommitShop();

        GetData(TriggerHistoryPage.Create(_shop.Replay(new HistoryRequest { AsOne = asOne }), "1")).GetProperty("unit").GetString().ShouldBe(expected);
    }

    [Fact]
    public void ACommitWithoutAPlanHasNoMap()
    {
        _shop.Git.Commit("fix: 1", ("mrepo.json", "{"));

        var step = GetData(CreatePage()).GetProperty("steps")[0];

        step.TryGetProperty("map", out _).ShouldBeFalse();
        step.GetProperty("errors").GetArrayLength().ShouldBe(1);
        step.GetProperty("stages").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public void WhatNeighboursShareIsStoredOnce()
    {
        _shop.CommitShop();
        _shop.Change("fix: 1", "src/Shop/Core/a.cs");
        _shop.Change("fix: 2", "src/Shop/Core/a.cs");

        var data = GetData(CreatePage());

        // The items of the repository, and the ones of the shop and of its API, which the events cover.
        data.GetProperty("lists").GetArrayLength().ShouldBe(3);
        GetTexts(data.GetProperty("texts")).ShouldBeUnique();
    }

    [GeneratedRegex("<script>(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex ScriptRegex();

    [GeneratedRegex("<style>(.*?)</style>", RegexOptions.Singleline)]
    private static partial Regex StyleRegex();

    [GeneratedRegex("<script type=\"application/json\" id=\"data\">(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex DataRegex();

    private static string Hash(string text)
    {
        return $"sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}";
    }

    private static JsonElement GetData(string page)
    {
        return JsonDocument.Parse(DataRegex().Matches(page).Single().Groups[1].Value).RootElement;
    }

    private static IEnumerable<string?> GetTexts(JsonElement list)
    {
        return list.EnumerateArray().Select(entry => entry.GetString());
    }

    private static IEnumerable<string?> GetList(JsonElement data, JsonElement index)
    {
        return GetTexts(data.GetProperty("lists")[index.GetInt32()]);
    }

    private static IEnumerable<string> GetItems(JsonElement data, JsonElement step)
    {
        foreach (var item in step.GetProperty("items").EnumerateArray())
        {
            foreach (var reason in item.GetProperty("reasons").EnumerateArray())
            {
                var texts = reason.EnumerateArray().Select(index => data.GetProperty("texts")[index.GetInt32()].GetString());
                yield return $"{item.GetProperty("path").GetString()} {item.GetProperty("mark").GetString()}: {string.Join("; ", texts)}";
            }
        }
    }

    private static string ReadPageFile(string name)
    {
        using var reader = new StreamReader(typeof(TriggerHistoryPage).Assembly.GetManifestResourceStream($"Timeline/{name}")!);
        return reader.ReadToEnd();
    }

    private string CreatePage()
    {
        return TriggerHistoryPage.Create(_shop.Replay(), "1.2.3");
    }
}

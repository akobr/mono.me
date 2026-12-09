using System.IO.Abstractions.TestingHelpers;

using _42.Platform.Storyteller.Api.Health;
using _42.Platform.Storyteller.Api.V1.Models;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.Health;

// The build GET v1/health/build answers: the commit of the assembly wins, build.json adds the time of that same commit, and
// a file that doesn't count is ignored with one warning that never quotes it.
public class BuildInfoProviderTests
{
    internal const string Commit = "63ed4d860cd2d5f7644c906d9430b6c285055498";
    internal const string OtherCommit = "4fb6fdad0c1e2d3f4a5b6c7d8e9f0a1b2c3d4e5f";
    internal const string BuiltAtText = "2026-12-06T10:00:00Z";

    internal static readonly string AppDirectory = MockUnixSupport.Path(@"C:\home\site\wwwroot");

    internal static readonly DateTimeOffset BuiltAt = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    // A marker in the files that must never reach the log.
    private const string Marker = "s3cr3t-marker";

    private static readonly string BuildFile = MockUnixSupport.Path(@"C:\home\site\wwwroot\build.json");

    // Files that don't count, with the reason of their warning.
    public static TheoryData<string, string> IgnoredFiles => new()
    {
        { BuildJson(OtherCommit, BuiltAtText), "it names another commit than the assembly" },
        { $$"""{ "Commit": "{{Commit}}", "Note": "{{Marker}}" """, "it is not valid JSON" },
        { $"not json {Marker}", "it is not valid JSON" },
        { string.Empty, "it is not valid JSON" },

        // Valid JSON, but a lone surrogate that GetString() refuses: the escape is in the file's text, not a C# char.
        { @"{ ""Commit"": ""\uD800"", ""BuiltAt"": ""2026-12-06T10:00:00Z"" }", "it is not valid JSON" },
        { $$"""{ "BuiltAt": "{{BuiltAtText}}", "Note": "{{Marker}}" }""", "it has no valid Commit" },
        { $$"""{ "Commit": "{{Marker}}", "BuiltAt": "{{BuiltAtText}}" }""", "it has no valid Commit" },
        { $$"""{ "Commit": "{{Commit[..10]}}", "BuiltAt": "{{BuiltAtText}}" }""", "it has no valid Commit" },
        { $$"""{ "Commit": "{{Commit}}0", "BuiltAt": "{{BuiltAtText}}" }""", "it has no valid Commit" },
        { $$"""{ "Commit": "{{Commit[..39]}}g", "BuiltAt": "{{BuiltAtText}}" }""", "it has no valid Commit" },
        { $$"""{ "Commit": 42, "BuiltAt": "{{BuiltAtText}}" }""", "it has no valid Commit" },
        { $"""["{Commit}", "{Marker}"]""", "it has no valid Commit" },
    };

    [Fact]
    public void Get_BuildJsonOfTheAssemblyCommit_GivesTheCommitAndTheTime()
    {
        var logger = new CapturingLogger<BuildInfoProvider>();
        var build = Provider(Files(BuildJson(Commit, BuiltAtText)), logger, Commit).Get();

        build.ShouldNotBeNull();
        build.Commit.ShouldBe(Commit);
        build.BuiltAt.ShouldBe(BuiltAt);
        build.Release.ShouldBeNull();
        logger.Entries.ShouldBeEmpty();
    }

    // Both commits in lower case before they are compared, and the answer in lower case.
    [Fact]
    public void Get_CommitsInUpperCase_AreTheSameCommitInLowerCase()
    {
        var logger = new CapturingLogger<BuildInfoProvider>();
        var build = Provider(Files(BuildJson(Commit.ToUpperInvariant(), BuiltAtText)), logger, $" {Commit.ToUpperInvariant()} ").Get();

        build.ShouldNotBeNull();
        build.Commit.ShouldBe(Commit);
        build.BuiltAt.ShouldBe(BuiltAt);
        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void Get_WithoutBuildJson_GivesTheAssemblyCommitWithoutATime()
    {
        var logger = new CapturingLogger<BuildInfoProvider>();
        var build = Provider(new MockFileSystem(), logger, Commit).Get();

        build.ShouldNotBeNull();
        build.Commit.ShouldBe(Commit);
        build.BuiltAt.ShouldBeNull();
        logger.Entries.ShouldBeEmpty();
    }

    // Only build.json next to the assembly counts, not one in another folder.
    [Fact]
    public void Get_BuildJsonElsewhere_IsNotRead()
    {
        var files = new MockFileSystem();
        files.AddFile(MockUnixSupport.Path(@"C:\home\site\build.json"), new MockFileData(BuildJson(Commit, BuiltAtText)));

        var build = Provider(files, new CapturingLogger<BuildInfoProvider>(), Commit).Get();

        build.ShouldNotBeNull();
        build.BuiltAt.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(IgnoredFiles))]
    public void Get_AFileThatDoesNotCount_IsIgnoredWithOneWarningThatNeverQuotesIt(string content, string reason)
    {
        var logger = new CapturingLogger<BuildInfoProvider>();
        var provider = Provider(Files(content), logger, Commit);

        var build = provider.Get();
        provider.Get();

        build.ShouldNotBeNull();
        build.Commit.ShouldBe(Commit);
        build.BuiltAt.ShouldBeNull();

        var warning = logger.Entries.ShouldHaveSingleItem();
        warning.Level.ShouldBe(LogLevel.Warning);
        warning.Message.ShouldBe($"The build.json of the package is ignored: {reason}.");
        warning.Exception.ShouldBeNull();
        ShouldNotQuoteTheFile(warning, content);
    }

    // The time alone doesn't make a file invalid: an unreadable BuiltAt is left out, without a warning.
    [Theory]
    [InlineData("""{ "Commit": "{0}", "BuiltAt": "yesterday" }""")]
    [InlineData("""{ "Commit": "{0}", "BuiltAt": 1765015200 }""")]
    [InlineData("""{ "Commit": "{0}", "BuiltAt": null }""")]
    [InlineData("""{ "Commit": "{0}" }""")]
    public void Get_WithoutAValidBuiltAt_KeepsTheCommitWithoutATime(string template)
    {
        var logger = new CapturingLogger<BuildInfoProvider>();
        var build = Provider(Files(template.Replace("{0}", Commit, StringComparison.Ordinal)), logger, Commit).Get();

        build.ShouldNotBeNull();
        build.Commit.ShouldBe(Commit);
        build.BuiltAt.ShouldBeNull();
        logger.Entries.ShouldBeEmpty();
    }

    // The other values the workflow writes (Repository, RunId, RunAttempt) are not read.
    [Fact]
    public void Get_TheWorkflowsBuildJson_GivesOnlyTheCommitAndTheTime()
    {
        var content = $$"""
            { "Commit": "{{Commit}}", "BuiltAt": "{{BuiltAtText}}", "Repository": "akobr/mono.me", "RunId": "123", "RunAttempt": "1" }
            """;

        var build = Provider(Files(content), new CapturingLogger<BuildInfoProvider>(), Commit).Get();

        build.ShouldBe(new BuildInfo { Commit = Commit, BuiltAt = BuiltAt });
    }

    // A build without git compiles an empty commit: then the file's commit (in lower case) and its time are the build.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0.10.63-alpha")]
    public void Get_NoAssemblyCommitAndAValidFile_GivesTheFilesCommitAndTime(string? assemblyCommit)
    {
        var logger = new CapturingLogger<BuildInfoProvider>();
        var build = Provider(Files(BuildJson(OtherCommit.ToUpperInvariant(), BuiltAtText)), logger, assemblyCommit).Get();

        build.ShouldNotBeNull();
        build.Commit.ShouldBe(OtherCommit);
        build.BuiltAt.ShouldBe(BuiltAt);
        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void Get_NoAssemblyCommitAndAFileThatDoesNotCount_GivesNullWithOneWarning()
    {
        var logger = new CapturingLogger<BuildInfoProvider>();
        var content = $$"""{ "Commit": "{{Marker}}" }""";

        Provider(Files(content), logger, string.Empty).Get().ShouldBeNull();

        var warning = logger.Entries.ShouldHaveSingleItem();
        warning.Message.ShouldBe("The build.json of the package is ignored: it has no valid Commit.");
        ShouldNotQuoteTheFile(warning, content);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Get_NeitherCommit_GivesNull(string? assemblyCommit)
    {
        var logger = new CapturingLogger<BuildInfoProvider>();

        Provider(new MockFileSystem(), logger, assemblyCommit).Get().ShouldBeNull();
        logger.Entries.ShouldBeEmpty();
    }

    // Read once, on the first call, and kept: a file changed or removed afterwards changes nothing.
    [Fact]
    public void Get_ReadsTheFileOnce()
    {
        var files = Files(BuildJson(Commit, BuiltAtText));
        var provider = Provider(files, new CapturingLogger<BuildInfoProvider>(), Commit);

        var first = provider.Get();
        files.File.WriteAllText(BuildFile, BuildJson(Commit, "2027-01-01T00:00:00Z"));
        var second = provider.Get();
        files.File.Delete(BuildFile);
        var third = provider.Get();

        first.ShouldNotBeNull().BuiltAt.ShouldBe(BuiltAt);
        second.ShouldBeSameAs(first);
        third.ShouldBeSameAs(first);
    }

    // Not when it is created: the first request reads it.
    [Fact]
    public void Get_ReadsTheFileOnTheFirstCall()
    {
        var files = new MockFileSystem();
        var provider = Provider(files, new CapturingLogger<BuildInfoProvider>(), Commit);

        files.AddFile(BuildFile, new MockFileData(BuildJson(Commit, BuiltAtText)));

        provider.Get().ShouldNotBeNull().BuiltAt.ShouldBe(BuiltAt);
    }

    [Fact]
    public async Task Get_CalledAtOnce_ReadsOnceAndAnswersTheSameBuild()
    {
        var logger = new CapturingLogger<BuildInfoProvider>();
        var provider = Provider(Files(BuildJson(OtherCommit, BuiltAtText)), logger, Commit);

        var builds = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => provider.Get(), TestContext.Current.CancellationToken)));

        builds[0].ShouldNotBeNull().Commit.ShouldBe(Commit);
        builds.ShouldAllBe(build => ReferenceEquals(build, builds[0]));
        logger.Entries.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(Commit, Commit)]
    [InlineData("63ED4D860CD2D5F7644C906D9430B6C285055498", Commit)]
    [InlineData(" 63ed4d860cd2d5f7644c906d9430b6c285055498\n", Commit)]
    [InlineData("63ed4d860c", null)]
    [InlineData("63ed4d860cd2d5f7644c906d9430b6c2850554980", null)]
    [InlineData("63ed4d860cd2d5f7644c906d9430b6c28505549z", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeCommit_AcceptsFortyHexCharactersOnly(string? value, string? expected)
    {
        BuildInfoProvider.NormalizeCommit(value).ShouldBe(expected);
    }

    internal static string BuildJson(string commit, string builtAt)
    {
        return $$"""{ "Commit": "{{commit}}", "BuiltAt": "{{builtAt}}" }""";
    }

    internal static MockFileSystem Files(string content)
    {
        var files = new MockFileSystem();
        files.AddFile(BuildFile, new MockFileData(content));
        return files;
    }

    private static BuildInfoProvider Provider(MockFileSystem files, ILogger logger, string? assemblyCommit)
    {
        return new BuildInfoProvider(files, logger, new ConfigurationBuilder().Build(), AppDirectory, assemblyCommit);
    }

    // Neither the message nor a structured value carries the marker, the file's commit or the file itself.
    private static void ShouldNotQuoteTheFile(CapturingLogger<BuildInfoProvider>.Entry warning, string content)
    {
        var texts = warning.Values.Select(value => value.Value?.ToString() ?? string.Empty).Append(warning.Message).ToList();

        foreach (var text in texts)
        {
            text.ShouldNotContain(Marker);
            text.ShouldNotContain(OtherCommit, Case.Insensitive);
            text.ShouldNotContain(Commit[..10], Case.Insensitive);

            if (content.Length > 0)
            {
                text.ShouldNotContain(content);
            }
        }
    }
}

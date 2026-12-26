using _42.Monorepo.Cli.ConventionalCommits;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.ConventionalCommits;

public class ConventionalParserTests
{
    [Theory]
    [InlineData("feat: x", "feat", "", false)]
    [InlineData("feat(platform): x", "feat", "platform", false)]
    [InlineData("fix(ui.admin): x", "fix", "ui.admin", false)]
    [InlineData("fix(cli, sdk/typescript)!: x", "fix", "cli, sdk/typescript", true)]
    public void TryParse_TakesEveryScope(string subject, string type, string scope, bool isBreaking)
    {
        new ConventionalParser(null).TryParseCommitMessage(subject, subject, out var message).ShouldBeTrue();

        message.Type.ShouldBe(type);
        message.Scope.ShouldBe(scope);
        message.IsBreakingChange.ShouldBe(isBreaking);
        message.Description.ShouldBe("x");
    }

    [Fact]
    public async Task TryParse_TakesNoLongerForACraftedSubject()
    {
        var subject = $"feat{new string(' ', 500_000)}x";

        // On another thread, so that it fails instead of running for minutes.
        var isParsed = await Task
            .Run(() => new ConventionalParser(null).TryParseCommitMessage(subject, subject, out _), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        isParsed.ShouldBeFalse();
    }

    [Theory]
    [InlineData("Merge pull request #12 from akobr/feat/a")]
    [InlineData("release of App (v.1.0.0)")]
    [InlineData("feat(a(b)): x")]
    public void TryParse_RefusesOtherSubjects(string subject)
    {
        new ConventionalParser(null).TryParseCommitMessage(subject, subject, out _).ShouldBeFalse();
    }
}

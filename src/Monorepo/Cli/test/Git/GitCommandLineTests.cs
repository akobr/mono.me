using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Processes;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Git;

/// <summary>
/// How git and gh are called, without starting them.
/// </summary>
public class GitCommandLineTests
{
    private readonly Mock<IProcessRunner> _runner = new();
    private readonly List<IReadOnlyList<string>> _calls = [];
    private readonly List<IReadOnlyDictionary<string, string>> _environments = [];

    /// <summary>
    /// The credentials of gh come last, so the ones of the user win, and the settings of the user are not changed.
    /// </summary>
    [Fact]
    public async Task ACallToTheRemote_CanUseGhAndNeverAsks()
    {
        Answer(0, string.Empty);

        await new GitCommandLine(_runner.Object).ReadRemoteRefsAsync("repository", "origin");

        var call = _calls.ShouldHaveSingleItem();
        call.Take(3).ShouldBe(["-c", "core.askPass=", "-c"]);
        call[3].ShouldStartWith("credential.helper=!");
        call[3].ShouldContain("gh auth git-credential \"$@\"");
        call.Skip(4).ShouldBe(["ls-remote", "--heads", "--tags", "origin"]);
        _environments[0]["GIT_TERMINAL_PROMPT"].ShouldBe("0");
        _environments[0]["GCM_INTERACTIVE"].ShouldBe("never");
    }

    [Theory]
    [InlineData("Jan Novák <jan@example.com> 1767225600 +0130", "Jan Novák", "jan@example.com", 90)]
    [InlineData("A <b> c <a@example.com> 1767225600 -0500\n", "A <b> c", "a@example.com", -300)]
    public async Task GetIdentity_ReadsWhatGitSays(string output, string name, string email, int offset)
    {
        Answer(0, output);

        var identity = await new GitCommandLine(_runner.Object).GetIdentityAsync("repository", "GIT_AUTHOR_IDENT");

        identity.Name.ShouldBe(name);
        identity.Email.ShouldBe(email);
        identity.When.ShouldBe(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        identity.When.Offset.TotalMinutes.ShouldBe(offset);
        _calls[0].ShouldBe(["-c", "user.useConfigOnly=true", "var", "GIT_AUTHOR_IDENT"]);
    }

    [Fact]
    public async Task AnError_HasTheTextOfGitWithoutHintsAndCredentials()
    {
        Answer(1, string.Empty, "fatal: unable to access 'https://robot:secret@example.com/shop.git/'\r\nhint: try again\n\nerror: http://token@example.com failed\n");

        var exception = await Should.ThrowAsync<GitCommandException>(() => new GitCommandLine(_runner.Object).ReadRemoteRefsAsync("repository", "origin"));

        exception.Message.ShouldBe("fatal: unable to access 'https://example.com/shop.git/'\nerror: http://example.com failed");
    }

    [Fact]
    public async Task AnErrorWithoutAText_NamesTheCommand()
    {
        Answer(5, string.Empty);

        (await Should.ThrowAsync<GitCommandException>(() => new GitCommandLine(_runner.Object).GetPushUrlAsync("repository", "origin")))
            .Message.ShouldBe("'git remote get-url --push origin' has failed without a message.");
    }

    [Theory]
    [InlineData("https://robot:secret@github.com/demo/shop.git\n", "https://github.com/demo/shop.git")]
    [InlineData("https://ghp_token@github.com/demo/shop.git\n", "https://github.com/demo/shop.git")]
    [InlineData("https://github.com/demo/shop.git\n", "https://github.com/demo/shop.git")]
    [InlineData("git@github.com:demo/shop.git\n", "git@github.com:demo/shop.git")]
    [InlineData("C:\\repositories\\shop\n", "C:\\repositories\\shop")]
    public async Task GetPushUrl_HasNoCredentials(string output, string expected)
    {
        Answer(0, output);

        (await new GitCommandLine(_runner.Object).GetPushUrlAsync("repository", "origin")).ShouldBe(expected);
    }

    [Fact]
    public async Task APullRequest_IsTheLastLineOfGh()
    {
        Answer(0, "Warning: 1 uncommitted change\nhttps://github.com/demo/shop/pull/7\n");

        var address = await new GitHubCommandLine(_runner.Object).CreatePullRequestAsync(
            "repository", new PullRequest("https://github.com/demo/shop", "main", "release/v.1.0.0", "title", "body"));

        address.ShouldBe("https://github.com/demo/shop/pull/7");
        _environments[0]["GH_PROMPT_DISABLED"].ShouldBe("1");
    }

    private void Answer(int exitCode, string output, string error = "")
    {
        _runner
            .Setup(runner => runner.RunAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), "repository", It.IsAny<IReadOnlyDictionary<string, string>>()))
            .Callback((string _, IReadOnlyList<string> arguments, string _, IReadOnlyDictionary<string, string> environment) =>
            {
                _calls.Add(arguments);
                _environments.Add(environment);
            })
            .ReturnsAsync(new ProcessResult(exitCode, output, error));
    }
}

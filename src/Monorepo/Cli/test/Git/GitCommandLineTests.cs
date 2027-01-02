using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.Triggers;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Git;

/// <summary>
/// How git and gh are called, without starting them.
/// </summary>
public class GitCommandLineTests
{
    private const string NO_CREDENTIALS = "fatal: could not read Username for 'https://github.com': terminal prompts disabled\n";
    private const string WRONG_CREDENTIALS = "fatal: Authentication failed for 'https://github.com/demo/shop.git/'\n";

    private readonly Mock<IProcessRunner> _runner = new();
    private readonly Mock<IProcessEnvironment> _variables = new();
    private readonly Queue<ProcessResult> _answers = new();
    private readonly List<IReadOnlyList<string>> _calls = [];
    private readonly List<IReadOnlyDictionary<string, string>> _environments = [];
    private readonly GitCommandLine _git;
    private string _sshCommand = string.Empty;

    public GitCommandLineTests()
    {
        _git = new GitCommandLine(_runner.Object, _variables.Object);

        _runner
            .Setup(runner => runner.RunAsync("git", new[] { "config", "--get", "core.sshCommand" }, "repository", It.IsAny<IReadOnlyDictionary<string, string>>()))
            .ReturnsAsync(() => new ProcessResult(_sshCommand.Length < 1 ? 1 : 0, _sshCommand, string.Empty));

        _runner
            .Setup(runner => runner.RunAsync(It.IsAny<string>(), It.Is<IReadOnlyList<string>>(arguments => arguments[0] != "config"), "repository", It.IsAny<IReadOnlyDictionary<string, string>>()))
            .Callback((string _, IReadOnlyList<string> arguments, string _, IReadOnlyDictionary<string, string> environment) =>
            {
                _calls.Add(arguments);
                _environments.Add(environment);
            })
            .ReturnsAsync(() => _answers.Dequeue());
    }

    [Fact]
    public async Task ACallToTheRemote_NeverAsks()
    {
        Answer(0, string.Empty);

        await _git.ReadRemoteRefsAsync("repository", "origin");

        _calls.ShouldHaveSingleItem().ShouldBe(["ls-remote", "--heads", "--tags", "origin"]);
        _environments[0]["GIT_TERMINAL_PROMPT"].ShouldBe("0");
        _environments[0]["GCM_INTERACTIVE"].ShouldBe("never");
        _environments[0]["GIT_ASKPASS"].ShouldBeEmpty();
        _environments[0]["LC_ALL"].ShouldBe("C.UTF-8");
        _environments[0]["LANGUAGE"].ShouldBeEmpty();
        _environments[0]["GIT_SSH_COMMAND"].ShouldBe("ssh -o BatchMode=yes");
    }

    /// <summary>
    /// The credentials of the user win. Without them, gh is the only helper, because another one would save its token.
    /// </summary>
    [Theory]
    [InlineData(NO_CREDENTIALS)]
    [InlineData(WRONG_CREDENTIALS)]
    public async Task OnlyWhenTheSignInFails_GhIsAsked(string error)
    {
        Answer(128, string.Empty, error);
        Answer(0, "0123456789012345678901234567890123456789\trefs/heads/main\n");

        var refs = await _git.ReadRemoteRefsAsync("repository", "origin");

        refs.Branches.Keys.ShouldBe(["main"]);
        _calls.Count.ShouldBe(2);
        _calls[0][0].ShouldBe("ls-remote");
        _calls[1].Take(3).ShouldBe(["-c", "credential.helper=", "-c"]);
        _calls[1][3].ShouldStartWith("credential.helper=!f() { unset GH_ENTERPRISE_TOKEN GITHUB_ENTERPRISE_TOKEN; ");
        _calls[1][3].ShouldContain("gh auth git-credential \"$@\"");
        _calls[1].Skip(4).ShouldBe(_calls[0]);
        _environments[1].ShouldBe(_environments[0]);
    }

    [Theory]
    [InlineData(NO_CREDENTIALS, NO_CREDENTIALS, "could not read Username")]
    [InlineData(WRONG_CREDENTIALS, NO_CREDENTIALS, "Authentication failed")]
    [InlineData(NO_CREDENTIALS, WRONG_CREDENTIALS, "Authentication failed")]
    [InlineData(NO_CREDENTIALS, "remote: Write access to repository not granted.\n", "Write access to repository not granted.")]
    public async Task WhenGhCannotHelp_TheErrorThatSaysMoreIsShown(string first, string second, string expected)
    {
        Answer(128, string.Empty, first);
        Answer(128, string.Empty, second);

        (await Should.ThrowAsync<GitCommandException>(() => _git.ReadRemoteRefsAsync("repository", "origin"))).Message.ShouldContain(expected);
    }

    [Fact]
    public async Task AnotherFailure_IsNotTriedAgain()
    {
        Answer(1, string.Empty, "error: failed to push some refs to 'https://github.com/demo/shop.git'");

        await Should.ThrowAsync<GitCommandException>(() => _git.PushAsync("repository", "origin"));

        _calls.ShouldHaveSingleItem();
    }

    /// <summary>
    /// The token for an enterprise server is only for the server that the user has named.
    /// </summary>
    [Theory]
    [InlineData("git.example.com", true)]
    [InlineData("git.example.com:8443", true)]
    [InlineData("git.example.com.helper=x; rm", false)]
    public async Task TheEnterpriseServer_HasItsOwnHelper(string host, bool isUsed)
    {
        _variables.Setup(variables => variables.GetVariable("GH_HOST")).Returns(host);
        Answer(128, string.Empty, NO_CREDENTIALS);
        Answer(0, string.Empty);

        await _git.ReadRemoteRefsAsync("repository", "origin");

        _calls[1].Count(argument => argument.StartsWith($"credential.https://{host}.helper=!f() {{ command -v gh", StringComparison.Ordinal)).ShouldBe(isUsed ? 1 : 0);
        _calls[1].Count(argument => argument is "-c").ShouldBe(isUsed ? 3 : 2);
    }

    /// <summary>
    /// SSH must not ask for a password or an unknown server. The options of other programs than OpenSSH are not known.
    /// </summary>
    [Theory]
    [InlineData(null, null, "", "ssh -o BatchMode=yes")]
    [InlineData("ssh -i key", null, "ssh -i other", "ssh -i key -o BatchMode=yes")]
    [InlineData(null, null, "ssh -i key\n", "ssh -i key -o BatchMode=yes")]
    [InlineData(null, null, "\"C:/Program Files/OpenSSH/ssh.exe\" -4\n", "\"C:/Program Files/OpenSSH/ssh.exe\" -4 -o BatchMode=yes")]
    [InlineData("'/usr/bin/ssh'", null, "", "'/usr/bin/ssh' -o BatchMode=yes")]
    [InlineData("plink -batch", null, "", null)]
    [InlineData(null, "C:\\PuTTY\\plink.exe", "", null)]
    [InlineData(null, "C:\\Windows\\System32\\OpenSSH\\ssh.exe", "", "'C:\\Windows\\System32\\OpenSSH\\ssh.exe' -o BatchMode=yes")]
    [InlineData(null, "/opt/the tools/ssh", "", "'/opt/the tools/ssh' -o BatchMode=yes")]
    [InlineData(null, "/opt/it's/ssh", "", "'/opt/it'\\''s/ssh' -o BatchMode=yes")]
    [InlineData(null, "/opt/it's/tortoise", "", null)]
    [InlineData(null, "/usr/bin/ssh", "ssh -4", "ssh -4 -o BatchMode=yes")]
    public async Task Ssh_NeverAsks(string? command, string? program, string setting, string? expected)
    {
        _variables.Setup(variables => variables.GetVariable("GIT_SSH_COMMAND")).Returns(command);
        _variables.Setup(variables => variables.GetVariable("GIT_SSH")).Returns(program);
        _sshCommand = setting;
        Answer(0, string.Empty);

        await _git.ReadRemoteRefsAsync("repository", "origin");

        _environments[0].GetValueOrDefault("GIT_SSH_COMMAND").ShouldBe(expected);
    }

    /// <summary>
    /// Jenkins gives the credentials of a job with this program. In the terminal of VS Code it opens a window.
    /// </summary>
    [Theory]
    [InlineData(null, null, true)]
    [InlineData("/tmp/jenkins-askpass.sh", null, false)]
    [InlineData("/vscode/askpass.sh", "/vscode/askpass-main.js", true)]
    public async Task TheProgramForPasswords_IsOnlyTheOneOfAPipeline(string? program, string? editor, bool isTurnedOff)
    {
        _variables.Setup(variables => variables.GetVariable("GIT_ASKPASS")).Returns(program);
        _variables.Setup(variables => variables.GetVariable("VSCODE_GIT_ASKPASS_MAIN")).Returns(editor);
        Answer(0, string.Empty);

        await _git.ReadRemoteRefsAsync("repository", "origin");

        _environments[0].GetValueOrDefault("GIT_ASKPASS").ShouldBe(isTurnedOff ? string.Empty : null);
    }

    [Theory]
    [InlineData("Jan Novák <jan@example.com> 1767225600 +0130", "Jan Novák", "jan@example.com", 90)]
    [InlineData("A <b> c <a@example.com> 1767225600 -0500\n", "A <b> c", "a@example.com", -300)]
    public async Task GetIdentity_ReadsWhatGitSays(string output, string name, string email, int offset)
    {
        Answer(0, output);

        var identity = await _git.GetIdentityAsync("repository", "GIT_AUTHOR_IDENT");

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

        var exception = await Should.ThrowAsync<GitCommandException>(() => _git.ReadRemoteRefsAsync("repository", "origin"));

        exception.Message.ShouldBe("fatal: unable to access 'https://example.com/shop.git/'\nerror: http://example.com failed");
    }

    [Fact]
    public async Task AnError_HasTheOutputOfAHookToo()
    {
        Answer(1, "2 tests have failed\n", "error: failed to push some refs\n");

        (await Should.ThrowAsync<GitCommandException>(() => _git.PushAsync("repository", "origin")))
            .Message.ShouldBe("2 tests have failed\nerror: failed to push some refs");
    }

    /// <summary>
    /// The output of a hook comes before the reason of git, so the end says the most.
    /// </summary>
    [Theory]
    [InlineData(17, 17, "line 5")]
    [InlineData(18, 17, "... 2 more lines ...")]
    [InlineData(500, 17, "... 484 more lines ...")]
    public async Task ALongError_HasItsStartAndItsEnd(int count, int expectedCount, string fifth)
    {
        Answer(1, string.Empty, string.Join('\n', Enumerable.Range(1, count).Select(number => $"line {number}")));

        var exception = await Should.ThrowAsync<GitCommandException>(() => _git.ReadRemoteRefsAsync("repository", "origin"));

        var lines = exception.Message.Split('\n');
        lines.Length.ShouldBe(expectedCount);
        lines[0].ShouldBe("line 1");
        lines[4].ShouldBe(fifth);
        lines[^1].ShouldBe($"line {count}");
    }

    /// <summary>
    /// Git reads the refs by the URL for a fetch, and the release goes to the one for a push.
    /// </summary>
    [Theory]
    [InlineData("https://robot:secret@example.com/fork.git\n", "https://robot:secret@example.com/fork.git")]
    [InlineData("https://example.com/shop.git\n", "origin")]
    public async Task ReadPushedRefs_ReadsTheRepositoryOfThePush(string pushUrl, string expected)
    {
        Answer(0, "https://example.com/shop.git\n");
        Answer(0, pushUrl);
        Answer(128, string.Empty);

        var exception = await Should.ThrowAsync<GitCommandException>(() => _git.ReadPushedRefsAsync("repository", "origin"));

        _calls[^1].ShouldBe(["ls-remote", "--heads", "--tags", expected]);
        exception.Message.ShouldNotContain("secret");
    }

    [Fact]
    public async Task AnErrorWithoutAText_NamesTheCommand()
    {
        Answer(5, string.Empty);

        (await Should.ThrowAsync<GitCommandException>(() => _git.GetPushUrlsAsync("repository", "origin")))
            .Message.ShouldBe("'git remote get-url --push --all origin' has failed without a message.");
    }

    [Theory]
    [InlineData("https://robot:secret@github.com/demo/shop.git\n", "https://github.com/demo/shop.git")]
    [InlineData("https://ghp_token@github.com/demo/shop.git\n", "https://github.com/demo/shop.git")]
    [InlineData("https://github.com/demo/shop.git\n", "https://github.com/demo/shop.git")]
    [InlineData("git@github.com:demo/shop.git\n", "git@github.com:demo/shop.git")]
    [InlineData("C:\\repositories\\shop\n", "C:\\repositories\\shop")]
    [InlineData("https://a@example.com/a.git\nhttps://b@example.com/b.git\n", "https://example.com/a.git", "https://example.com/b.git")]
    public async Task GetPushUrls_HasNoCredentials(string output, params string[] expected)
    {
        Answer(0, output);

        (await _git.GetPushUrlsAsync("repository", "origin")).ShouldBe(expected);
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
        _answers.Enqueue(new ProcessResult(exitCode, output, error));
    }
}

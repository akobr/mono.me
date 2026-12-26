using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Execution;
using _42.Monorepo.Cli.Triggers.Planning;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Execution;

public class EventEnvironmentTests
{
    [Fact]
    public void TheScriptGetsOnlyTheDeclaredSecrets()
    {
        var variables = Create("""{ "TOKEN": "a", "OTHER": "b", "github_token": "c" }""", "TOKEN");

        variables["MREPO_EVENT"].ShouldBe("deploy");
        variables["MREPO_AFFECTED"].ShouldBe("src/A/App\nsrc/A/Lib");
        variables["MREPO_TRIGGER_REASON"].ShouldBe("because");
        variables["TOKEN"].ShouldBe("a");
        variables.Values.ShouldNotContain("b");

        // Null removes it from the environment that the script inherits.
        variables.ShouldContainKey("MREPO_SECRETS");
        variables["MREPO_SECRETS"].ShouldBeNull();
    }

    [Fact]
    public void WithoutADeclaredSecretNothingIsRead()
    {
        Create("not JSON").Keys.ShouldBe(["MREPO_EVENT", "MREPO_AFFECTED", "MREPO_TRIGGER_REASON", "MREPO_SECRETS"], ignoreOrder: true);
    }

    [Theory]
    [InlineData(null, "passes none in MREPO_SECRETS")]
    [InlineData("""{ "TOKEN": "" }""", "The secrets TOKEN have no value. Add them to the environment 'prod'.")]
    [InlineData("""{ "OTHER": "x" }""", "The secrets TOKEN have no value")]
    [InlineData("super-secret", "is no JSON object")]
    [InlineData("""["super-secret"]""", "is no JSON object")]
    public void AMissingSecretStopsBeforeTheScript(string? secrets, string expected)
    {
        var exception = Should.Throw<TriggerException>(() => Create(secrets, "TOKEN"));

        exception.Message.ShouldContain(expected);
        exception.Message.ShouldNotContain("super-secret");
    }

    private static IReadOnlyDictionary<string, string?> Create(string? secrets, params string[] declared)
    {
        var environment = new Mock<IProcessEnvironment>();
        environment.Setup(variables => variables.GetVariable("MREPO_SECRETS")).Returns(secrets);

        var planned = new PlannedEvent("deploy", "src/A")
        {
            Script = "deploy",
            Runner = "ubuntu-latest",
            Environment = "prod",
            Affected = ["src/A/App", "src/A/Lib"],
            Secrets = declared,
            Reason = "because",
        };

        return EventEnvironment.Create(planned, environment.Object);
    }
}

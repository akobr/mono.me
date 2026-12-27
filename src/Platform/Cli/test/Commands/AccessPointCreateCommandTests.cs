using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Commands.AccessPoints;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.UnitTests.Authentication;
using _42.Platform.Storyteller.Sdk;
using Moq;
using Sharprompt;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// account points create asks for the type of a new organization only, and never a private person, who can have a personal
// one only. The SDK mock is strict, so a call the command should not make fails the test.
public class AccessPointCreateCommandTests
{
    private const string OrganizationQuestion = "Select existing organization or create new";
    private const string TypeQuestion = "Is your organization personal or commercial?";
    private const string PrivatePersonLine = "The organization will be personal, because you signed up as a private person. For a commercial one, first switch to business on the account page of the admin UI.";

    private readonly RecordingConsole _console = new();
    private readonly Mock<IAccessApiClient> _accessApi = new(MockBehavior.Strict);
    private readonly List<string> _prompts = [];
    private string _organization = "Create new";
    private string _type = "Commercial";
    private SelectOptions<string>? _typeOptions;
    private AccessPointCreate? _sent;

    public AccessPointCreateCommandTests()
    {
        _console.Mock.Setup(console => console.Select(It.IsAny<SelectOptions<string>>()))
            .Returns<SelectOptions<string>>(options =>
            {
                _prompts.Add(options.Message);

                if (options.Message == OrganizationQuestion)
                {
                    return _organization;
                }

                _typeOptions = options;
                return _type;
            });

        _console.Mock.Setup(console => console.Input(It.IsAny<InputOptions<string>>()))
            .Returns<InputOptions<string>>(options =>
            {
                _prompts.Add(options.Message);
                return options.Message == "Name of your organization" ? "contoso" : "payments";
            });

        _accessApi.Setup(api => api.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<CancellationToken>()))
            .Callback((AccessPointCreate body, CancellationToken _) => _sent = body)
            .ReturnsAsync(new AccessPoint());
    }

    // An account that accepted no agreements says nothing, and acts for a business.
    [Theory]
    [InlineData("Business", "Commercial")]
    [InlineData("Business", "Personal")]
    [InlineData(null, "Commercial")]
    [InlineData(null, "Personal")]
    public async Task ANewOrganization_GetsTheTypeOfTheAnswer(string? signedUpAs, string type)
    {
        AnAccount(signedUpAs);
        _type = type;

        (await Execute()).ShouldBe(ExitCodes.SUCCESS);

        _prompts.ShouldBe([OrganizationQuestion, "Name of your organization", TypeQuestion, "Name of your new project"]);
        _sent.ShouldNotBeNull();
        _sent.Organization.ShouldBe("contoso");
        _sent.Project.ShouldBe("payments");
        _sent.OrganizationType.ShouldBe(type);
        _console.Lines.ShouldNotContain(PrivatePersonLine);
    }

    // The items are the values the API takes, and as in 'account register' nothing is preselected.
    [Fact]
    public async Task TheQuestion_OffersBothTypes_AndPreselectsNone()
    {
        AnAccount("Business");

        await Execute();

        _typeOptions.ShouldNotBeNull();
        _typeOptions.Items.ShouldBe(["Commercial", "Personal"]);
        _typeOptions.Items.Select(_typeOptions.TextSelector).ShouldBe([
            "Commercial (for a company, a sole trader, or my employer)",
            "Personal (for myself, outside any business)",
        ]);
        _typeOptions.DefaultValue.ShouldBeNull();
    }

    [Fact]
    public async Task ANewOrganizationOfAPrivatePerson_IsPersonal_AndTheCommandSaysWhy()
    {
        AnAccount("Consumer");

        (await Execute()).ShouldBe(ExitCodes.SUCCESS);

        _prompts.ShouldBe([OrganizationQuestion, "Name of your organization", "Name of your new project"]);
        _console.Lines[0].ShouldBe(PrivatePersonLine);
        _sent!.OrganizationType.ShouldBe("Personal");
    }

    [Theory]
    [InlineData("Business")]
    [InlineData("Consumer")]
    [InlineData(null)]
    public async Task AProjectInAnExistingOrganization_SendsNoType(string? signedUpAs)
    {
        AnAccount(signedUpAs);
        _organization = "acme";

        (await Execute()).ShouldBe(ExitCodes.SUCCESS);

        _prompts.ShouldBe([OrganizationQuestion, "Name of your new project"]);
        _sent!.Organization.ShouldBe("acme");
        _sent.OrganizationType.ShouldBeNull();
        _console.Lines.ShouldNotContain(PrivatePersonLine);
    }

    // An older API reads the same body as before for a project in an existing organization.
    [Fact]
    public void WithoutAType_TheBodyHasNone()
    {
        Newtonsoft.Json.JsonConvert.SerializeObject(new AccessPointCreate { Organization = "acme", Project = "web" })
            .ShouldBe("""{"Organization":"acme","Project":"web"}""");
    }

    // The command leaves a refusal to Program, which prints what ReadError finds; the client declares 400 and 409.
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "InvalidOrganizationType", "The organization 'acme' exists and is Commercial: its type is not changed by adding a project to it.")]
    [InlineData(HttpStatusCode.Conflict, "PersonalOrganizationExists", "The account '1' has a personal organization already, 'ada'. An account has one: switch it to a commercial one first.")]
    [InlineData(HttpStatusCode.Conflict, "BusinessAccountRequired", "A commercial organization needs a business account.")]
    public async Task ARefusal_KeepsTheMessageAndTheCodeOfTheServer(HttpStatusCode status, string errorCode, string message)
    {
        AnAccount("Business");
        var handler = new ScriptedHttpHandler().Respond(status, $$"""{"Message":"{{message}}","ErrorCode":"{{errorCode}}"}""");
        var client = new AccessApiClient(new HttpClient(handler));
        _accessApi.Setup(api => api.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<CancellationToken>()))
            .Returns((AccessPointCreate body, CancellationToken cancellationToken) => client.CreateAccessPointAsync(body, cancellationToken));

        var refusal = await Should.ThrowAsync<ApiException>(Execute);

        refusal.ShouldBeOfType<ApiException<ErrorResponse>>();
        KeyValueConsoleExtensions.ReadError(refusal).ShouldBe((message, errorCode));
        (await Program.RunAsync(() => throw refusal, [])).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
    }

    private void AnAccount(string? signedUpAs)
    {
        _accessApi.Setup(api => api.GetAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new _42.Platform.Storyteller.Sdk.Account
        {
            Id = "1",
            Name = "Ada",
            UserName = "ada@example.com",
            SignedUpAs = signedUpAs,
            AccessMap = new Dictionary<string, AccountRole> { ["acme"] = AccountRole.Owner, ["acme.web"] = AccountRole.Owner },
        });
    }

    private Task<int> Execute()
    {
        return new AccessPointCreateCommand(_console.Object, _accessApi.Object, Mock.Of<IUserSettingsStore>()).OnExecuteAsync();
    }
}

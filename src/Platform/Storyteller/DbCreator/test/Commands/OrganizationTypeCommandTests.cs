using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.DbCreator.Commands;

namespace _42.Platform.Storyteller.DbCreator.UnitTests.Commands;

public class OrganizationTypeCommandTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("user_01owner")]
    public async Task TheChange_IsASuccess(string? account)
    {
        var @operator = new RecordingOperator();
        var command = new OrganizationTypeCommand(@operator) { Organization = " Acme ", Type = "Personal", Account = account };

        (await command.OnExecuteAsync()).ShouldBe(ExitCodes.SUCCESS);

        @operator.Calls.ShouldBe([("acme", "Personal", account)]);
    }

    // The operator's refusals are the input's: nothing was changed, and the tool isn't broken.
    [Theory]
    [InlineData("unknown")]
    [InlineData("conflict")]
    [InlineData("type")]
    public async Task ARefusal_IsWrongInput(string refusal)
    {
        var command = new OrganizationTypeCommand(new RecordingOperator
        {
            Refusal = refusal switch
            {
                "unknown" => new NotFoundException("The organization 'acme' doesn't exist."),
                "conflict" => OrganizationTypeRules.PersonalOrganizationExists("user_01owner", "other"),
                _ => new InvalidInputException("'Private' is no type.", ErrorCodes.InvalidOrganizationType),
            },
        })
        {
            Organization = "acme",
            Type = "Personal",
        };

        (await command.OnExecuteAsync()).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
    }

    private sealed class RecordingOperator : IOrganizationOperator
    {
        public Exception? Refusal { get; init; }

        public List<(string Organization, string Type, string? AccountId)> Calls { get; } = [];

        public Task<OrganizationTypeChange> SetTypeAsync(string organization, string type, string? accountId = null)
        {
            Calls.Add((organization, type, accountId));
            return Refusal is null
                ? Task.FromResult(new OrganizationTypeChange(organization, OrganizationTypes.Commercial, type, accountId))
                : Task.FromException<OrganizationTypeChange>(Refusal);
        }
    }
}

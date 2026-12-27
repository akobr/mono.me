using System.ComponentModel.DataAnnotations;
using System.Drawing;
using System.Threading.Tasks;
using _42.CLI.Toolkit;
using _42.Platform.Storyteller.Accessing;
using McMaster.Extensions.CommandLineUtils;
using Console = Colorful.Console;

namespace _42.Platform.Storyteller.DbCreator.Commands;

[Command(Name, Description = "Set the type of an organization, Personal or Commercial. The API only makes a personal one commercial; the way back is here. Changes the organization and its account, creates and seeds nothing.")]
public class OrganizationTypeCommand : IAsyncCommand
{
    public const string Name = "type";

    private readonly IOrganizationOperator _operator;

    public OrganizationTypeCommand(IOrganizationOperator @operator)
    {
        _operator = @operator;
    }

    [Required]
    [Argument(0, "organization", Description = "The name of the organization.")]
    public string? Organization { get; set; }

    [Required]
    [Argument(1, "type", Description = "Personal or Commercial.")]
    public string? Type { get; set; }

    [Option("--account", CommandOptionType.SingleValue, ValueName = "account-id", Description = "The Owner a personal organization belongs to, who has no other personal one. Default: the only Owner.")]
    public string? Account { get; set; }

    public async Task<int> OnExecuteAsync()
    {
        try
        {
            var change = await _operator.SetTypeAsync(
                Organization!.Trim().ToLowerInvariant(),
                Type!.Trim(),
                string.IsNullOrWhiteSpace(Account) ? null : Account.Trim());

            Console.WriteLine(change switch
            {
                { IsChanged: true } => $"The organization '{change.Organization}' is {change.Type} now, it was {change.PreviousType}{Of(change.AccountId)}.",
                { IsAccountRepaired: true } => $"The organization '{change.Organization}' is {change.Type} already{Of(change.AccountId)}. The account didn't name it, and does now.",
                _ => $"The organization '{change.Organization}' is {change.Type} already{Of(change.AccountId)}: nothing was changed.",
            });
            return ExitCodes.SUCCESS;
        }
        catch (StorytellerException exception)
        {
            // a wrong type or account, an unknown organization, or another personal organization of the account
            Console.Write("! ", Color.Magenta);
            Console.WriteLine(exception.Message);
            return ExitCodes.ERROR_WRONG_INPUT;
        }
    }

    private static string Of(string? accountId)
    {
        return accountId is null ? string.Empty : $" (of the account {accountId})";
    }
}

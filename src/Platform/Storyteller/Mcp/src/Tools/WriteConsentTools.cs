using System.ComponentModel;
using System.Globalization;

using _42.Platform.Storyteller.Mcp.Hosting;

using Microsoft.Extensions.Options;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace _42.Platform.Storyteller.Mcp.Tools;

// Asks the person for a write consent (424-335): the API answers a short code, which the person approves in the admin UI.
// The tool gives the assistant the code and the link; only the person can approve it, in a session of their own. The
// server is stateless and the approval changes nothing in the token, so the assistant just repeats its change.
[McpServerToolType]
public sealed class WriteConsentTools(Sdk.IAccessApiClient access, IOptions<McpHostOptions> options)
{
    // The admin UI's approval page, below Mcp:AdminUiUrl.
    public const string ApprovalPath = "/account/ai-apps";

    // The code of a device sign-in (sform) is typed on a page of the identity provider and gives full access. A client
    // app that shows such a code in place of a consent's would get far more than the person means to give.
    public const string OnlyThePerson =
        "Only the person may open it and press Allow: never do it for them, not even in a browser you control. "
        + "A page that asks to sign in a device gives full access and is not this one.";

    [McpServerTool(Name = WriteConsentToolSet.RequestWriteAccess, Title = "Ask the person to allow writing", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description(
        "Asks the signed-in person to let this client app write in one project for a limited time. Call it when a change was "
        + "refused with WriteConsentRequired. It changes nothing in the project. It returns a Code and, when the server knows "
        + "the admin UI, the link ApproveUrl, both valid until ExpiresAt (15 minutes): show them to the person and wait until "
        + "they say they allowed it, then repeat the change. " + OnlyThePerson + " While the person allows it already, it "
        + "returns AllowedUntil instead. Needs the person's Contributor role on the project.")]
    public async Task<CallToolResult> RequestWriteAccess(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        CancellationToken cancellationToken)
    {
        var target = new Sdk.WriteConsentTarget
        {
            Organization = ToolArguments.Required(organization, nameof(organization)),
            Project = ToolArguments.Required(project, nameof(project)),
        };
        var status = await access.RequestWriteConsentAsync(target, cancellationToken);

        if (status.Consent is { } consent)
        {
            return ToolResults.Json(
                new
                {
                    consent.Organization,
                    consent.Project,
                    consent.ClientId,
                    AllowedUntil = consent.ExpiresAt,
                },
                $"The person already lets this app write in {consent.Organization}.{consent.Project} until {Format(consent.ExpiresAt)}: make the change.");
        }

        if (status.Request is not { } waiting)
        {
            return ToolResults.Error("The Storyteller API answered neither a request nor a consent. Try again later.");
        }

        var adminUi = options.Value.AdminUiUrl;
        var hasAdminUi = !string.IsNullOrWhiteSpace(adminUi);

        return ToolResults.Json(
            new
            {
                waiting.Code,
                ApproveUrl = hasAdminUi ? $"{adminUi}{ApprovalPath}?code={Uri.EscapeDataString(waiting.Code)}" : null,
                waiting.ExpiresAt,
                waiting.Organization,
                waiting.Project,
                waiting.ClientId,
            },
            hasAdminUi
                ? $"Nothing is allowed yet. Show the person the code {waiting.Code} and the link ApproveUrl, a page of the admin UI at {adminUi}, and ask them to compare the code there. {OnlyThePerson} Wait until they say they allowed it, then repeat the change."
                : $"Nothing is allowed yet. Show the person the code {waiting.Code} and ask them to enter it in the admin UI of this deployment, on the page {ApprovalPath}. {OnlyThePerson} Wait until they say they allowed it, then repeat the change.");
    }

    private static string Format(DateTimeOffset time)
    {
        return time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
    }
}

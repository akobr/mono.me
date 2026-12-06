using System.Diagnostics.CodeAnalysis;
using _42.Platform.Storyteller.Deleting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Exhibitions;

// The exhibition is never deleted or purged while the deployment offers it: its organization and its project answer a
// delete and a purge request with 409 ExhibitionInUse, and the purge leaves a job of either waiting.
public sealed class ExhibitionDeletionProtection : IDeletionProtection
{
    public const string Reason = "The exhibition uses this target.";

    private readonly IOptions<ExhibitionOptions> _options;

    public ExhibitionDeletionProtection(IOptions<ExhibitionOptions> options)
    {
        _options = options;
    }

    public bool IsProtected(string accessPointKey, [NotNullWhen(true)] out string? reason)
    {
        var exhibition = _options.Value;

        if (exhibition.IsConfigured
            && !string.IsNullOrWhiteSpace(accessPointKey)
            && (string.Equals(accessPointKey.Trim(), exhibition.Organization, StringComparison.OrdinalIgnoreCase)
                || string.Equals(accessPointKey.Trim(), exhibition.ProjectKey, StringComparison.OrdinalIgnoreCase)))
        {
            reason = Reason;
            return true;
        }

        reason = null;
        return false;
    }
}

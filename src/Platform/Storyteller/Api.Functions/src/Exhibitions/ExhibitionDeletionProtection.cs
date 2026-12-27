using System.Diagnostics.CodeAnalysis;
using _42.Platform.Storyteller.Deleting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Exhibitions;

// The exhibition is never deleted or purged while the deployment offers it: its organization and its project answer a
// delete and a purge request with 409 ExhibitionInUse, and the purge leaves a job of either waiting.
//
// The API's own configuration may name the project at run time (OwnConfigurationEntryPoint), so every question reads the
// current settings:
//   - while only the pins are set (the organization and the owner, at every start of a pinned deployment and until the
//     first read of its own configuration), the project is not known yet, so every project of the organization is
//     protected with it, and the purge asks again soon;
//   - a document that fails the validation throws until the provider rolled it back; meanwhile the last valid settings
//     hold, so a broken document never opens the exhibition to a delete.
public sealed class ExhibitionDeletionProtection : IDeletionProtection
{
    public const string Reason = "The exhibition uses this target.";
    public const string UndecidedReason = "The project of the organization's exhibition is not known yet; try again in a few minutes.";

    private readonly IOptionsMonitor<ExhibitionOptions> _options;
    private volatile ExhibitionOptions _lastValid = new();

    public ExhibitionDeletionProtection(IOptionsMonitor<ExhibitionOptions> options)
    {
        _options = options;
        Read();
    }

    public bool IsProtected(string accessPointKey, [NotNullWhen(true)] out string? reason)
    {
        reason = FindReason(accessPointKey);
        return reason is not null;
    }

    public TimeSpan GetRetryDelay(string accessPointKey)
    {
        return FindReason(accessPointKey) == UndecidedReason
            ? DeletionTiming.UndecidedProtectionRetry
            : DeletionTiming.ProtectedRetry;
    }

    private string? FindReason(string accessPointKey)
    {
        var exhibition = Read();

        if (string.IsNullOrWhiteSpace(accessPointKey) || (!exhibition.IsConfigured && !exhibition.IsPinned))
        {
            return null;
        }

        var key = accessPointKey.Trim();

        if (string.Equals(key, exhibition.Organization, StringComparison.OrdinalIgnoreCase))
        {
            return Reason;
        }

        if (exhibition.IsConfigured)
        {
            return string.Equals(key, exhibition.ProjectKey, StringComparison.OrdinalIgnoreCase) ? Reason : null;
        }

        return key.StartsWith($"{exhibition.Organization}.", StringComparison.OrdinalIgnoreCase) ? UndecidedReason : null;
    }

    private ExhibitionOptions Read()
    {
        try
        {
            return _lastValid = _options.CurrentValue;
        }
        catch (OptionsValidationException)
        {
            return _lastValid;
        }
    }
}

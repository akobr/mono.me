using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>Stops the start of a host when a volume is in two places.</summary>
internal sealed class VolumeMapValidator(IEventRegistry? registry = null) : IValidateOptions<VolumeMap>
{
    public ValidateOptionsResult Validate(string? name, VolumeMap options)
    {
        var failures = options.GetConflicts().Select(CreateMessage).ToArray();

        return failures.Length > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }

    private string CreateMessage(IGrouping<string, VolumeRegistration> places)
    {
        var crumbs = (registry?.GetEvents<VolumeEventAttribute, string>() ?? [])
            .Where(model => (model.Event.VolumeKey ?? VolumeKeys.Default) == places.Key)
            .Select(static model => $"'{model.CrumbKey}'")
            .Distinct()
            .ToArray();
        var listeners = crumbs.Length > 0 ? $" It is the volume of an event of {string.Join(" and ", crumbs)}." : string.Empty;

        return $"The volume '{places.Key}' is in more than one place: {string.Join(" and ", places.Select(static place => place.ToString()).Order(StringComparer.Ordinal))}.{listeners}"
            + " Register each volume once. An application with several stores names all its volumes, so it uses AddBlobVolume() and not AddBlobVolumes().";
    }
}

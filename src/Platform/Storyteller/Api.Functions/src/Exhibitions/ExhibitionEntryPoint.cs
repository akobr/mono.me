using _42.Platform.Storyteller.Deleting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Platform.Storyteller.Api.Exhibitions;

public static class ExhibitionEntryPoint
{
    private const string Organization = $"{ExhibitionOptions.SectionName}:{nameof(ExhibitionOptions.Organization)}";
    private const string Project = $"{ExhibitionOptions.SectionName}:{nameof(ExhibitionOptions.Project)}";
    private const string Owner = $"{ExhibitionOptions.SectionName}:{nameof(ExhibitionOptions.Owner)}";

    // One or two of the three Exhibition settings (but the pins: the organization and the owner without the project, and
    // those only while the own configuration is on, as nothing else could name the project), a name that is no valid
    // name, or an owner with white space around it, stops the start. A document of the own
    // configuration that fails is applied and rolled back in the same pass of the provider: its rebind throws, the
    // provider restores the last applied document, and until then (that pass) ExhibitionHttp does not offer the
    // exhibition and logs a warning. The rejected document is not applied again at the next poll. The message names the
    // settings, never their values.
    public static IServiceCollection AddExhibition(this IServiceCollection services, IConfiguration configuration, bool ownConfigurationEnabled = false)
    {
        services.AddOptions<ExhibitionOptions>()
            .Bind(configuration.GetSection(ExhibitionOptions.SectionName))
            .Validate(
                options => options.IsValid,
                $"{Organization}, {Project} and {Owner} must be set together or not at all, or {Organization} and {Owner} alone, while the API's own configuration names the project; {Organization} and {Project} must be valid names: 2 to 63 lower-case letters, digits or hyphens, starting with a letter or a digit; {Owner} must have no surrounding white space.")
            .Validate(
                options => ownConfigurationEnabled || !options.IsPinned,
                $"{Organization} and {Owner} without {Project} wait for the API's own configuration to name the project, but it is off (OwnConfiguration__Enabled): set {Project} too, or turn the own configuration on.")
            .ValidateOnStart();

        // The exhibition's organization and project are protected from deletion while the deployment offers them; the pins
        // alone protect every project of the organization, until the platform names the exhibition's.
        services.Replace(ServiceDescriptor.Singleton<IDeletionProtection, ExhibitionDeletionProtection>());
        return services;
    }
}

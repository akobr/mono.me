using System;
using System.Collections.Generic;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Configuration;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Cli.Commands;

// sform's default project and view after a delete (spec 424-390, 18). A default of the settings file that names the
// deleted target is cleared (a project, also one of a deleted organization) or set back to 'default' (a view of the
// default project), with a note. A default that an environment variable gives (SFORM_access__*, STORYTELLER_PROJECT,
// STORYTELLER_VIEW) gets a note only: sform never changes the environment. Best effort: the delete is done already, so a
// settings file that cannot be read or written is reported and the command goes on.
internal sealed class DeletedDefaults
{
    private readonly IExtendedConsole _console;
    private readonly IUserSettingsStore _settings;
    private readonly AccessDefaultOptions _effective;
    private readonly MachineSignInSettings? _environment;

    public DeletedDefaults(IExtendedConsole console, IUserSettingsStore settings, AccessDefaultOptions effective, MachineSignInSettings? environment)
    {
        _console = console;
        _settings = settings;
        _effective = effective;
        _environment = environment;
    }

    // After the delete of an organization (a key without a dot) or a project.
    public void ForgetProject(string pointKey)
    {
        var stored = ReadStored();
        var storedKey = stored is { Organization: { } organization, Project: { } project } ? $"{organization}.{project}" : null;

        if (storedKey is not null && IsIn(pointKey, storedKey))
        {
            try
            {
                _settings.Update(ConfigurationSections.ACCESS, UserSettingsSchema.AccessChanges(null, null, null));
                _console.WriteLine($"'{storedKey}' was your default project, so sform cleared it; choose another with 'sform account set'.");
            }
            catch (UserSettingsException exception)
            {
                _console.WriteImportant($"The default project could not be cleared: {exception.Message}");
            }
        }

        // The SFORM_access__ variables win over the file: the options that the commands use differ from it.
        if (_effective is { OrganizationName: { } effectiveOrganization, ProjectName: { } effectiveProject }
            && $"{effectiveOrganization}.{effectiveProject}" is var effectiveKey
            && IsIn(pointKey, effectiveKey)
            && !string.Equals(effectiveKey, storedKey, StringComparison.OrdinalIgnoreCase))
        {
            _console.WriteLine($"Your default project '{effectiveKey}' comes from the SFORM_access__ environment variables, which sform does not change; point them at another project.");
        }

        if (_environment?.Project is { } variable && IsIn(pointKey, variable))
        {
            _console.WriteLine($"STORYTELLER_PROJECT names '{variable}', which sform does not change; point it at another project.");
        }
    }

    // After the delete of a view of the project.
    public void ForgetView(string organization, string project, string view)
    {
        var projectKey = $"{organization}.{project}";
        var stored = ReadStored();
        var isStored = stored is { Organization: { } storedOrganization, Project: { } storedProject, View: { } storedView }
            && Same($"{storedOrganization}.{storedProject}", projectKey)
            && Same(storedView, view);

        if (isStored)
        {
            try
            {
                _settings.Update(
                    ConfigurationSections.ACCESS,
                    new Dictionary<string, JToken?> { [UserSettingsSchema.VIEW_NAME] = new JValue(Platform.Storyteller.Constants.DefaultViewName) });
                _console.WriteLine($"'{view}' was the default view of your default project '{projectKey}', so sform set it back to '{Platform.Storyteller.Constants.DefaultViewName}'.");
            }
            catch (UserSettingsException exception)
            {
                _console.WriteImportant($"The default view could not be set back: {exception.Message}");
            }
        }

        if (!isStored
            && _effective is { OrganizationName: { } effectiveOrganization, ProjectName: { } effectiveProject, ViewName: { } effectiveView }
            && Same($"{effectiveOrganization}.{effectiveProject}", projectKey)
            && Same(effectiveView, view))
        {
            _console.WriteLine($"Your default view '{view}' comes from the SFORM_access__ environment variables, which sform does not change; point them at another view.");
        }

        // STORYTELLER_VIEW belongs to the project of STORYTELLER_PROJECT, or to the default project.
        var environmentProject = _environment?.Project
            ?? (_effective is { OrganizationName: { } organizationName, ProjectName: { } projectName } ? $"{organizationName}.{projectName}" : null);

        if (_environment?.View is { } variable && Same(variable, view) && environmentProject is not null && Same(environmentProject, projectKey))
        {
            _console.WriteLine($"STORYTELLER_VIEW names '{variable}', which sform does not change; point it at another view.");
        }
    }

    // A project key is in the deleted target: the project itself, or a project of the deleted organization.
    private static bool IsIn(string pointKey, string projectKey)
    {
        return pointKey.Contains('.', StringComparison.Ordinal)
            ? Same(projectKey, pointKey)
            : projectKey.StartsWith($"{pointKey}.", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Same(string left, string right)
    {
        return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    // The access section of the settings file (or of its legacy file); null when it cannot be read.
    private (string? Organization, string? Project, string? View)? ReadStored()
    {
        try
        {
            var section = _settings.Read()[ConfigurationSections.ACCESS].Values;

            return (
                UserSettingsSchema.ParseText(UserSettingsSchema.GetValue(section, UserSettingsSchema.ORGANIZATION_NAME)),
                UserSettingsSchema.ParseText(UserSettingsSchema.GetValue(section, UserSettingsSchema.PROJECT_NAME)),
                UserSettingsSchema.ParseText(UserSettingsSchema.GetValue(section, UserSettingsSchema.VIEW_NAME)));
        }
        catch (UserSettingsException exception)
        {
            _console.WriteImportant($"The default project could not be read: {exception.Message}");
            return null;
        }
    }
}

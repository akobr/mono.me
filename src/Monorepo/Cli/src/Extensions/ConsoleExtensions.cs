using System;
using System.ComponentModel.DataAnnotations;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Versioning;
using Semver;

namespace _42.Monorepo.Cli.Extensions
{
    public static class ConsoleExtensions
    {
        public static SemVersion AskForVersion(this IExtendedConsole @this, string message, SemVersion defaultVersion)
        {
            var versionInput = @this.Input<string>(message, $"{defaultVersion}");

            if (!VersionText.TryParse(versionInput, out var newVersion))
            {
                throw new InvalidOperationException("A version needs to be a valid semantic version.");
            }

            return newVersion;
        }

        public static VersionTemplate AskForVersionTemplate(this IExtendedConsole @this, string message, string defaultTemplate)
        {
            return @this.AskForVersionTemplate(message, new VersionTemplate(defaultTemplate));
        }

        /// <summary>
        /// Asks until the answer is a version.
        /// </summary>
        /// <returns>The offered template itself when it is accepted, because '1.0' can stand for the version 1.0.4.</returns>
        public static VersionTemplate AskForVersionTemplate(this IExtendedConsole @this, string message, VersionTemplate offeredTemplate)
        {
            var templateInput = @this.Input<string>(message, offeredTemplate.Template, [ValidateVersion]);

            return templateInput == offeredTemplate.Template
                ? offeredTemplate
                : new VersionTemplate(templateInput);
        }

        public static void WriteInvalidVersion(this IExtendedConsole @this, string? text)
        {
            @this.WriteImportant(GetInvalidVersionMessage(text).ThemedError(@this.Theme));
        }

        private static ValidationResult ValidateVersion(object? input)
        {
            var text = input as string;

            return VersionText.TryParse(text, out _)
                ? ValidationResult.Success!
                : new ValidationResult(GetInvalidVersionMessage(text));
        }

        private static string GetInvalidVersionMessage(string? text)
        {
            return $"'{text}' is not a version. Use a format such as 1.0, 1.0.0 or 1.0-beta.1.";
        }
    }
}

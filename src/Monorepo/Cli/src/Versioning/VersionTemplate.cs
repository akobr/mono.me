using System.Diagnostics.CodeAnalysis;
using System.Linq;
using _42.Monorepo.Cli.Extensions;
using Semver;

namespace _42.Monorepo.Cli.Versioning
{
    public class VersionTemplate : IVersionTemplate
    {
        public VersionTemplate(string template)
        {
            Template = template;
            Version = VersionText.Parse(template);
        }

        public VersionTemplate(string template, SemVersion version)
        {
            Template = template;
            Version = version.With();
        }

        public string Template { get; }

        public SemVersion Version { get; }

        public bool HasPatch => Template.TakeWhile(c => c is not ('-' or '+')).Count(c => c == '.') > 1;

        /// <summary>
        /// Creates the template of a calculated version with as many parts as the template that it replaces.
        /// </summary>
        public static VersionTemplate CreateLike(IVersionTemplate? replaced, SemVersion version)
        {
            return new VersionTemplate(version.ToTemplate(replaced?.HasPatch ?? false), version);
        }

        public override string ToString()
        {
            return Version.ToString();
        }

        public static bool TryParse(string template, [MaybeNullWhen(false)] out VersionTemplate model)
        {
            if (!VersionText.TryParse(template, out var version))
            {
                model = null;
                return false;
            }

            model = new VersionTemplate(template, version);
            return true;
        }
    }
}

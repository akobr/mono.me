using System;
using System.Globalization;
using Semver;

namespace _42.Monorepo.Cli.Extensions
{
    public static class SemVersionExtensions
    {
        public static string ToTemplate(this SemVersion @this)
        {
            return string.IsNullOrEmpty(@this.Prerelease)
                ? $"{@this.Major}.{@this.Minor}"
                : $"{@this.Major}.{@this.Minor}-{@this.Prerelease}";
        }

        /// <summary>
        /// Gets the numbers of the version. The method <see cref="SemVersion.ToVersion"/> of Semver throws for a prerelease and for metadata.
        /// </summary>
        public static Version ToNumericVersion(this SemVersion @this)
        {
            return int.TryParse(@this.Metadata, NumberStyles.None, CultureInfo.InvariantCulture, out var revision)
                ? new Version((int)@this.Major, (int)@this.Minor, (int)@this.Patch, revision)
                : new Version((int)@this.Major, (int)@this.Minor, (int)@this.Patch);
        }

        public static SemVersion ToSemVersion(this Version @this)
        {
            var patch = @this.Build > 0 ? @this.Build : 0;
            var metadata = @this.Revision > 0
                ? new string[] { @this.Revision.ToString(CultureInfo.InvariantCulture) }
                : null;

            return new SemVersion(@this.Major, @this.Minor, patch, metadata: metadata);
        }
    }
}

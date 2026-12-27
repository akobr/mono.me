using System;
using System.Globalization;
using Semver;

namespace _42.Monorepo.Cli.Extensions
{
    public static class SemVersionExtensions
    {
        public static string ToTemplate(this SemVersion @this, bool withPatch = false)
        {
            var numbers = withPatch
                ? $"{@this.Major}.{@this.Minor}.{@this.Patch}"
                : $"{@this.Major}.{@this.Minor}";

            return string.IsNullOrEmpty(@this.Prerelease)
                ? numbers
                : $"{numbers}-{@this.Prerelease}";
        }

        public static SemVersion GetNextMajor(this SemVersion @this)
        {
            return new SemVersion(@this.Major + 1, 0);
        }

        public static SemVersion GetNextMinor(this SemVersion @this)
        {
            return new SemVersion(@this.Major, @this.Minor + 1);
        }

        /// <summary>
        /// Gets the next patch version, which stays a prerelease when this one is: '1.0.1-beta.1' after '1.0.0-beta.1'.
        /// </summary>
        public static SemVersion GetNextPatch(this SemVersion @this)
        {
            return @this.WithPatch(@this.Patch + 1).WithoutMetadata();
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

using System;
using System.Globalization;
using _42.Monorepo.Cli.Versioning;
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

        public static SemVersion GetNext(this SemVersion @this, ReleaseChange change)
        {
            return change switch
            {
                ReleaseChange.Major => @this.GetNextMajor(),
                ReleaseChange.Minor => @this.GetNextMinor(),
                _ => @this.GetNextPatch(),
            };
        }

        /// <summary>
        /// Gets the stable version that comes after this prerelease. It is the final version, '2.0.0' after '2.0.0-beta.1',
        /// unless the changes since the last stable release need a higher one.
        /// </summary>
        /// <param name="lastStable">The last stable release before the prerelease, or null when there is none.</param>
        /// <param name="change">The greatest change since the last stable release.</param>
        public static SemVersion GetNextStable(this SemVersion @this, SemVersion? lastStable, ReleaseChange change)
        {
            var finalVersion = @this.WithoutPrereleaseOrMetadata();

            if (lastStable is null)
            {
                return finalVersion;
            }

            // In 0.x a final version with a new minor number is high enough for a breaking change: '0.10.0' after '0.9.0'.
            // When it is too low, such as '0.9.1', the next version is the one after a stable release: '1.0.0'.
            var minimum = change is ReleaseChange.Major && lastStable.Major == 0
                ? lastStable.GetNextMinor()
                : lastStable.GetNext(change);

            return finalVersion.ComparePrecedenceTo(minimum) >= 0
                ? finalVersion
                : lastStable.GetNext(change);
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

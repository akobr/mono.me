using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Deleting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// What the exhibition protects from a deletion, read from the current settings on every question: the API's own
// configuration names the project, changes it or takes the exhibition away while the API runs.
public class ExhibitionDeletionProtectionTests
{
    private const string Organization = "fourth-wall";
    private const string Project = "fourth-wall.toons-and-tyrants";
    private const string Backstage = "fourth-wall.backstage";

    private static readonly string[] Keys = [Organization, Project, Backstage, "fourth-wall-2", "fourth-wall-2.web", "acme.toons-and-tyrants"];

    [Fact]
    public void TheExhibition_ProtectsItsOrganizationAndItsProject()
    {
        Protected(Create(Settings("toons-and-tyrants"))).ShouldBe([Organization, Project]);
    }

    [Fact]
    public void WithoutAnExhibition_NothingIsProtected()
    {
        Protected(Create(new TestOptionsMonitor<ExhibitionOptions>(new ExhibitionOptions()))).ShouldBeEmpty();
    }

    // The keys of a route are compared without their case and the white space around them, as the store reads them.
    [Theory]
    [InlineData(" Fourth-Wall ")]
    [InlineData("FOURTH-WALL.Toons-And-Tyrants")]
    public void AKey_IsComparedAsTheStoreReadsIt(string key)
    {
        Create(Settings("toons-and-tyrants")).IsProtected(key, out var reason).ShouldBeTrue();
        reason.ShouldBe(ExhibitionDeletionProtection.Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void AnEmptyKey_IsNotProtected(string key)
    {
        Create(Settings("toons-and-tyrants")).IsProtected(key, out var reason).ShouldBeFalse();
        reason.ShouldBeNull();
    }

    // The pins alone: which project the exhibition is comes with the first read of the own configuration, so no project
    // of the organization may go before it; then only the named one is protected.
    [Fact]
    public void ThePins_ProtectEveryProjectOfTheOrganization_UntilTheProjectIsNamed()
    {
        var settings = Settings(null);
        var protection = Create(settings);

        Protected(protection).ShouldBe([Organization, Project, Backstage]);
        protection.IsProtected(Organization, out var organizationReason).ShouldBeTrue();
        organizationReason.ShouldBe(ExhibitionDeletionProtection.Reason);
        protection.IsProtected(Backstage, out var projectReason).ShouldBeTrue();
        projectReason.ShouldBe(ExhibitionDeletionProtection.UndecidedReason);

        settings.Value = Settings("toons-and-tyrants").Value;
        Protected(protection).ShouldBe([Organization, Project]);
    }

    // The purge asks again the next day, but soon while the project is not known: a job of another project of the
    // organization, due right after a start, does not wait a day for nothing.
    [Fact]
    public void TheRetryOfThePurge_IsShort_WhileTheProjectIsNotKnown()
    {
        var settings = Settings(null);
        var protection = Create(settings);

        protection.GetRetryDelay(Backstage).ShouldBe(DeletionTiming.UndecidedProtectionRetry);
        protection.GetRetryDelay(Organization).ShouldBe(DeletionTiming.ProtectedRetry);

        settings.Value = Settings("toons-and-tyrants").Value;
        protection.GetRetryDelay(Project).ShouldBe(DeletionTiming.ProtectedRetry);
    }

    [Fact]
    public void AnotherProject_NamedAtRunTime_IsProtectedAtOnce()
    {
        var settings = Settings("toons-and-tyrants");
        var protection = Create(settings);
        Protected(protection).ShouldBe([Organization, Project]);

        settings.Value = Settings("backstage").Value;
        Protected(protection).ShouldBe([Organization, Backstage]);

        settings.Value = new ExhibitionOptions();
        Protected(protection).ShouldBeEmpty();
    }

    // A document that fails the validation throws until the provider rolled it back: the last valid settings hold, also
    // when nobody asked before it broke.
    [Fact]
    public void InvalidSettings_KeepTheLastValidOnes()
    {
        var settings = Settings("toons-and-tyrants");
        var protection = Create(settings);

        settings.Failure = Invalid();
        Protected(protection).ShouldBe([Organization, Project]);

        settings.Failure = null;
        settings.Value = Settings("backstage").Value;
        Protected(protection).ShouldBe([Organization, Backstage]);
    }

    private static OptionsValidationException Invalid()
    {
        return new OptionsValidationException(string.Empty, typeof(ExhibitionOptions), ["Exhibition:Project is not a valid name."]);
    }

    private static ExhibitionDeletionProtection Create(TestOptionsMonitor<ExhibitionOptions> settings)
    {
        return new ExhibitionDeletionProtection(settings);
    }

    private static TestOptionsMonitor<ExhibitionOptions> Settings(string? project)
    {
        return new TestOptionsMonitor<ExhibitionOptions>(new ExhibitionOptions { Organization = Organization, Project = project, Owner = "owner-1" });
    }

    private static string[] Protected(ExhibitionDeletionProtection protection)
    {
        return Keys.Where(key => protection.IsProtected(key, out _)).ToArray();
    }
}

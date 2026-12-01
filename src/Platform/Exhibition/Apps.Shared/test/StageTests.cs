using System.IO.Abstractions;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Configuring;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The stage itself: what it loads, and that its writes behave as the writes of the platform.
public class StageTests
{
    private static readonly DateTimeOffset Now = ExhibitStage.BaselineNow;

    private readonly ExhibitStage _stage = ExhibitStage.Load(new FileSystem());

    [Fact]
    public void Load_ReadsTheWholeSetIntoTheStage()
    {
        (_stage.Organization, _stage.Project, _stage.View).ShouldBe(("fourth-wall", "toons-and-tyrants", "stage"));
        _stage.AnnotationKeys.Count.ShouldBe(30);
        _stage.AnnotationKeys.Count(key => key.StartsWith("exe.", StringComparison.Ordinal)).ShouldBe(10);
        _stage.AnnotationKeys.ShouldAllBe(key => _stage.GetVersion(key) == 1);
        _stage.KeyValueKeys.Count.ShouldBe(20);
        _stage.GetKeyValue("globex.takeover.target").ShouldBe(new StageKeyValue("globex.takeover.target", KeyValueProtection.Public, "East Coast", "text/plain", 1));
    }

    [Fact]
    public void GetAnnotation_AnswersTheStoredAnnotation()
    {
        var department = _stage.GetAnnotation("cnt.acme.rocket-skates");

        department.Value<string>("AnnotationType").ShouldBe("Context");
        department.Value<string>("AnnotationKey").ShouldBe("cnt.acme.rocket-skates");
        department.Value<string>("Name").ShouldBe("rocket-skates");
        (department.Value<string>("ProjectName"), department.Value<string>("ViewName")).ShouldBe(("toons-and-tyrants", "stage"));
        department.Value<string>("Title").ShouldBe("Rocket-Powered Skates & Uncontrolled Propulsion");
        department["Labels"]!.Values<string>().ShouldBe(["propulsion", "mobility", "hazardous"]);
        department["Values"]!.Value<int>("topSpeedKmh").ShouldBe(1200);
        department["IsDisabled"].ShouldBeNull();

        // dates stay the text of the set, with its offset
        _stage.GetAnnotation("exe.acme.crm.rocket-skates").Value<string>("ExpiresAt").ShouldBe("2027-04-01T00:00:00-07:00");
        _stage.GetAnnotation("unt.social.casual-friday-enforcer").Value<string>("UnitDefinition").ShouldBe("0 8 * * FRI");
    }

    [Fact]
    public void GetStatus_FollowsTheLifecycleOfTheSet()
    {
        _stage.GetStatus("exe.acme.crm.rocket-skates", Now).ShouldBe(AnnotationStatus.Active);
        _stage.GetStatus("exe.acme.crm.rocket-skates", Now.AddYears(2)).ShouldBe(AnnotationStatus.Expired);
        _stage.GetStatus("exe.globex.social.doomsday-ux", Now.AddYears(2)).ShouldBe(AnnotationStatus.Expired);
        _stage.GetStatus("unt.social.casual-friday-enforcer", Now).ShouldBe(AnnotationStatus.Scheduled);
    }

    [Fact]
    public void GetOwnConfiguration_IsTheStoredDocument_AndACopy()
    {
        var own = _stage.GetOwnConfiguration("usg.acme.crm");

        own.SelectToken("crm.tickets.prefix")!.Value<string>().ShouldBe("BOOM");
        own.SelectToken("application.url")!.Value<string>().ShouldBe("@[https://@acme.boomdesk.host/@acme.boomdesk.apiVersion]");

        own["crm"]!["tickets"]!["prefix"] = "changed";
        _stage.GetOwnConfiguration("usg.acme.crm").SelectToken("crm.tickets.prefix")!.Value<string>().ShouldBe("BOOM");
    }

    [Fact]
    public async Task ResolveAsync_LeavesTheSecretOfTheSetAsStored()
    {
        var resolved = await _stage.ResolveAsync("exe.globex.crm.talent-acquisition", Now);

        resolved.SelectToken("crm.ransom.escrowPin")!.Value<string>().ShouldBe("@secret(globex.lairforce.escrowPin)");
        resolved.SelectToken("crm.ransom.defaultAmount")!.Value<long>().ShouldBe(100_000_000_000);
    }

    [Fact]
    public async Task ResolveAsync_ReadsTheGivenClock()
    {
        var first = await _stage.ResolveAsync("exe.globex.social.doomsday-ux", Now);
        var later = await _stage.ResolveAsync("exe.globex.social.doomsday-ux", Now.AddHours(36));

        first.SelectToken("social.countdown.endsAt")!.Value<string>().ShouldBe("2026-12-08T10:00:00Z");
        later.SelectToken("social.countdown.endsAt")!.Value<string>().ShouldBe("2026-12-09T22:00:00Z");
    }

    [Fact]
    public void PatchConfiguration_ThatChanges_MakesAVersion_AndTheRestoreAnother()
    {
        _stage.PatchConfiguration("usg.acme.crm", Replace("/crm/tickets/prefix", "KABOOM")).ShouldBeTrue();

        _stage.GetVersion("usg.acme.crm").ShouldBe(2);
        _stage.GetOwnConfiguration("usg.acme.crm").SelectToken("crm.tickets.prefix")!.Value<string>().ShouldBe("KABOOM");

        _stage.PatchConfiguration("usg.acme.crm", Replace("/crm/tickets/prefix", "BOOM")).ShouldBeTrue();

        _stage.GetVersion("usg.acme.crm").ShouldBe(3);
        JToken.DeepEquals(_stage.GetOwnConfiguration("usg.acme.crm"), ExhibitStage.Load(new FileSystem()).GetOwnConfiguration("usg.acme.crm")).ShouldBeTrue();

        // only the written document has versions
        _stage.GetVersion("exe.acme.crm.rocket-skates").ShouldBe(1);
    }

    [Fact]
    public void PatchConfiguration_ThatChangesNothing_KeepsTheVersion()
    {
        _stage.PatchConfiguration("usg.acme.crm", Replace("/crm/tickets/prefix", "BOOM")).ShouldBeFalse();
        _stage.PatchConfiguration("usg.acme.cad", Replace("/cad/simulation/gravity", 0)).ShouldBeFalse();
        _stage.PatchConfiguration("usg.acme.crm", []).ShouldBeFalse();

        _stage.GetVersion("usg.acme.crm").ShouldBe(1);
        _stage.GetVersion("usg.acme.cad").ShouldBe(1);
    }

    [Fact]
    public void PatchConfiguration_ReplaceOfAMissingPath_Throws_AndWritesNothing()
    {
        var before = _stage.GetOwnConfiguration("usg.acme.crm");

        var exception = Should.Throw<JsonPatchException>(() => _stage.PatchConfiguration("usg.acme.crm", Replace("/crm/tickets/suffix", "!")));

        exception.Kind.ShouldBe(JsonPatchFailureKind.OperationFailed);
        _stage.GetVersion("usg.acme.crm").ShouldBe(1);
        JToken.DeepEquals(_stage.GetOwnConfiguration("usg.acme.crm"), before).ShouldBeTrue();
    }

    [Fact]
    public void PatchConfiguration_IsOneWrite_SoAFailedOperationLeavesTheEarlierOnesUnwritten()
    {
        var patch = new JArray(Replace("/crm/tickets/prefix", "KABOOM")[0], Replace("/crm/tickets/suffix", "!")[0]);

        Should.Throw<JsonPatchException>(() => _stage.PatchConfiguration("usg.acme.crm", patch)).OperationIndex.ShouldBe(1);

        _stage.GetOwnConfiguration("usg.acme.crm").SelectToken("crm.tickets.prefix")!.Value<string>().ShouldBe("BOOM");
    }

    [Fact]
    public void PatchAnnotation_MergesValuesNameByName()
    {
        _stage.PatchAnnotation("cnt.acme.rocket-skates", new JObject { ["Values"] = new JObject { ["topSpeedKmh"] = 900 } }).ShouldBeTrue();

        var values = _stage.GetAnnotation("cnt.acme.rocket-skates")["Values"]!;
        values.Value<int>("topSpeedKmh").ShouldBe(900);
        values.Value<string>("headOfDepartment").ShouldBe("Rhoda Rocket");
        values.Children().Count().ShouldBe(8);
        _stage.GetAnnotationRevision("cnt.acme.rocket-skates").ShouldBe(2);

        // a patch of an annotation is no version of its configuration
        _stage.GetVersion("cnt.acme.rocket-skates").ShouldBe(1);
    }

    [Fact]
    public void PatchAnnotation_ThatChangesNothing_KeepsTheRevision()
    {
        _stage.PatchAnnotation("cnt.acme.rocket-skates", new JObject { ["Values"] = new JObject { ["topSpeedKmh"] = 1200 } }).ShouldBeFalse();
        _stage.PatchAnnotation("sbt.acme", new JObject { ["Values"] = new JObject { ["brandColor"] = "#E8412C" } }).ShouldBeFalse();

        // an annotation that was never disabled is not disabled, so false is no change
        _stage.PatchAnnotation("exe.acme.crm.tunnel-painting", new JObject { ["IsDisabled"] = false }).ShouldBeFalse();
        _stage.PatchAnnotation("exe.acme.crm.tunnel-painting", new JObject { ["ExpiresAt"] = null }).ShouldBeFalse();
        _stage.PatchAnnotation("exe.acme.crm.rocket-skates", new JObject { ["ExpiresAt"] = "2027-04-01T00:00:00-07:00" }).ShouldBeFalse();

        _stage.GetAnnotationRevision("cnt.acme.rocket-skates").ShouldBe(1);
        _stage.GetAnnotationRevision("sbt.acme").ShouldBe(1);
        _stage.GetAnnotationRevision("exe.acme.crm.tunnel-painting").ShouldBe(1);
        _stage.GetAnnotationRevision("exe.acme.crm.rocket-skates").ShouldBe(1);
    }

    [Fact]
    public void PatchAnnotation_SetsAndUnsetsTheLifecycle()
    {
        _stage.PatchAnnotation("exe.acme.crm.rocket-skates", new JObject { ["ExpiresAt"] = null }).ShouldBeTrue();

        _stage.GetAnnotation("exe.acme.crm.rocket-skates")["ExpiresAt"].ShouldBeNull();
        _stage.GetStatus("exe.acme.crm.rocket-skates", Now.AddYears(2)).ShouldBe(AnnotationStatus.Active);

        _stage.PatchAnnotation("exe.acme.crm.rocket-skates", new JObject { ["IsDisabled"] = true }).ShouldBeTrue();

        _stage.GetAnnotation("exe.acme.crm.rocket-skates").Value<bool>("IsDisabled").ShouldBeTrue();
        _stage.GetStatus("exe.acme.crm.rocket-skates", Now).ShouldBe(AnnotationStatus.Disabled);
        _stage.GetAnnotationRevision("exe.acme.crm.rocket-skates").ShouldBe(3);

        // the rest of the annotation stays
        _stage.GetAnnotation("exe.acme.crm.rocket-skates")["Labels"]!.Values<string>().ShouldBe(["production", "renewal-due"]);
    }

    [Fact]
    public void PatchAnnotation_WithAMemberTheAnnotationDoesNotHave_Throws()
    {
        var exception = Should.Throw<InvalidInputException>(() => _stage.PatchAnnotation("sbt.acme", new JObject { ["Colour"] = "#0E8A7D" }));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidAnnotation);
        _stage.GetAnnotationRevision("sbt.acme").ShouldBe(1);
    }

    [Fact]
    public void SetKeyValue_ThatChanges_MakesAVersion_AndTheSameValueDoesNot()
    {
        _stage.SetKeyValue("globex.takeover.target", "East Coast").ShouldBeFalse();
        _stage.SetKeyValue("globex.takeover.target", "East Coast", "text/plain").ShouldBeFalse();
        _stage.GetKeyValueVersion("globex.takeover.target").ShouldBe(1);

        _stage.SetKeyValue("globex.takeover.target", "West Coast").ShouldBeTrue();

        _stage.GetKeyValue("GLOBEX.takeover.target").ShouldBe(new StageKeyValue("globex.takeover.target", KeyValueProtection.Public, "West Coast", "text/plain", 2));
    }

    [Fact]
    public void SetKeyValue_WithAnotherContentType_IsAChange()
    {
        _stage.SetKeyValue("globex.takeover.target", "East Coast", contentType: null).ShouldBeTrue();

        _stage.GetKeyValueVersion("globex.takeover.target").ShouldBe(2);
    }

    [Fact]
    public void SetKeyValue_OfTheSecretOrOfAMissingPair_IsRefused()
    {
        Should.Throw<AccessDeniedException>(() => _stage.SetKeyValue("globex.lairforce.escrowPin", "1234"));
        Should.Throw<NotFoundException>(() => _stage.SetKeyValue("globex.takeover.date", "soon")).ErrorCode.ShouldBe(ErrorCodes.KeyValueNotFound);

        _stage.GetKeyValueVersion("globex.lairforce.escrowPin").ShouldBe(1);
    }

    [Fact]
    public async Task AKeyTheSetDoesNotHave_IsNotFound()
    {
        Should.Throw<NotFoundException>(() => _stage.GetAnnotation("cnt.acme.jet-packs")).ErrorCode.ShouldBe(ErrorCodes.AnnotationNotFound);
        Should.Throw<NotFoundException>(() => _stage.GetOwnConfiguration("cnt.acme.jet-packs"));
        Should.Throw<NotFoundException>(() => _stage.GetVersion("cnt.acme.jet-packs"));
        Should.Throw<NotFoundException>(() => _stage.PatchConfiguration("cnt.acme.jet-packs", Replace("/a", 1)));
        Should.Throw<NotFoundException>(() => _stage.PatchAnnotation("cnt.acme.jet-packs", new JObject { ["IsDisabled"] = true }));
        await Should.ThrowAsync<NotFoundException>(() => _stage.ResolveAsync("exe.acme.crm.jet-packs", Now));
    }

    private static JArray Replace(string path, JToken value)
    {
        return [new JObject { ["op"] = "replace", ["path"] = path, ["value"] = value }];
    }
}

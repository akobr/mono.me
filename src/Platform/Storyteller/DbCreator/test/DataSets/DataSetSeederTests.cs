using System.IO.Abstractions.TestingHelpers;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.DbCreator.Configuration;
using _42.Platform.Storyteller.DbCreator.DataSets;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace _42.Platform.Storyteller.DbCreator.UnitTests.DataSets;

// The seeder over fakes of the import, the bulk writer, the record store and the access model: the order of the steps,
// what they share, and what is written when.
public class DataSetSeederTests
{
    private const string Owner = "user_01owner";
    private const string Organization = "fabrikam";
    private const string Project = "invoicing-suite";
    private const string Manifest = """{ "Organization": "fabrikam", "Project": "invoicing-suite" }""";

    // the settings of the styled sets: two types, a time zone and a date format
    private const string Settings = """
        {
          "Format": "2s.project-settings.v1",
          "Types": { "sbt": { "Label": "Customer", "Color": "blue" }, "rst": { "Label": "Module", "Icon": "i-lucide-puzzle" } },
          "DefaultTimeZone": "Europe/Oslo",
          "DateFormat": "dd.mm.yyyy"
        }
        """;

    private static readonly string Tool = MockUnixSupport.Path(@"C:\tool");

    private readonly MockFileSystem _fileSystem = new();
    private readonly Mock<IAccessService> _access = new();
    private readonly Mock<IViewService> _views = new();
    private readonly FakeProjectSettingsService _settings = new();
    private readonly FakeViewImporter _importer = new();
    private readonly FakeBulkWriter _bulkWriter = new();
    private readonly FakeRecordStore _records = new();
    private readonly List<string> _writes = [];

    public DataSetSeederTests()
    {
        _access.Setup(access => access.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<AccessCaller>()))
            .Callback<AccountCreate, AccessCaller>((model, _) => _writes.Add($"account {model.IdentityId} {model.UserName}"))
            .ReturnsAsync((AccountCreate model, AccessCaller _) => new Account { Id = model.IdentityId, UserName = model.UserName, Name = model.Name, AccessMap = new Dictionary<string, AccountRole>() });
        _access.Setup(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()))
            .Callback<AccessPointCreate, AccessCaller>((model, _) => _writes.Add($"project {model.Organization}.{model.Project} {model.OwnerId} {model.ProjectDescription}"))
            .ReturnsAsync((AccessPointCreate model, AccessCaller _) => new AccessPoint { Key = $"{model.Organization}.{model.Project}", AccessMap = new Dictionary<string, AccountRole>() });
        _views.Setup(views => views.GetViewsAsync(Organization, Project, false, true))
            .ReturnsAsync([new View { Name = "default", IsDefault = true }]);
        _views.Setup(views => views.CreateViewAsync(Organization, Project, It.IsAny<ViewCreate>(), AuditActor.System))
            .Callback<string, string, ViewCreate, AuditActor>((_, _, model, _) => _writes.Add($"view {model.Name} {model.Description}"))
            .ReturnsAsync((string _, string _, ViewCreate model, AuditActor _) => new View { Name = model.Name, IsRegistered = true });
    }

    [Fact]
    public async Task Seed_CreatesTheTargetThenRunsTheStepsWithOneOverlay()
    {
        AddShowcase();
        _importer.FailingKeys.Add("sbt.bad");

        var run = await Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["showcase"], Owner = Owner }, TestContext.Current.CancellationToken);

        // the account first, so the project's membership is mirrored into it; the view after the project
        _writes.ShouldBe(
        [
            $"account {Owner} {Owner}",
            $"project {Organization}.{Project} {Owner} The invoices.",
            "view preview A preview.",
        ]);
        run.Target.ShouldBe(new DataSetTarget(Organization, Project, "preview"));
        run.Provisioning.ShouldBe(new DataSetProvisioning(true, true, true, true));

        // the annotation files, then annotations.jsonl in bulk, then the other documents with the same overlay
        _importer.Calls.Count.ShouldBe(2);
        _importer.Calls[0].Files.Select(file => file.Path).ShouldBe(["annotations/sbt.a.json", "annotations/sbt.bad.json"]);
        _importer.Calls[1].Files.Select(file => file.Path).ShouldBe(["configurations/cnt.bad.x.conf.json", "configurations/sbt.a.conf.json"]);
        _importer.Calls[1].Overlay.ShouldBeSameAs(_importer.Calls[0].Overlay);
        _importer.Calls.ShouldAllBe(call => call.Options.Actor == AuditActor.System && call.Options.Existing == ViewImportExisting.Skip && !call.Options.DryRun);
        _importer.Calls[0].View.ShouldBe("preview");

        // what hangs on the failed file is not sent, and fails what hangs on it in turn
        var sent = _bulkWriter.Calls.ShouldHaveSingleItem();
        sent.Annotations.Select(annotation => annotation.AnnotationKey).ShouldBe(["cnt.a.x", "sbt.g-1", "sbt.g-2"]);
        sent.Annotations.ShouldAllBe(annotation => annotation.ProjectName == Project && annotation.ViewName == "preview");
        sent.Options.DryRun.ShouldBeFalse();
        _importer.Calls[1].FailedAtStart.ShouldBe(["sbt.bad", "cnt.bad.x", "exe.bad.r.x"], ignoreOrder: true);

        var set = run.Sets.ShouldHaveSingleItem();
        set.Items.Select(item => (item.Path, item.Line, item.AnnotationKey, item.Outcome, item.ErrorCode)).ShouldBe(
        [
            ("annotations/sbt.bad.json", null, "sbt.bad", ViewImportOutcome.Failed, ErrorCodes.InvalidAnnotation),
            ("annotations.jsonl", 2, "cnt.bad.x", ViewImportOutcome.Skipped, ErrorCodes.DependencyFailed),
            ("annotations.jsonl", 3, "exe.bad.r.x", ViewImportOutcome.Skipped, ErrorCodes.DependencyFailed),
            ("annotations.jsonl", 5, "sbt.a", ViewImportOutcome.Failed, ErrorCodes.DuplicateFile),
        ]);
        set.Items[1].Message.ShouldBe("The ancestor sbt.bad failed in this import.");
        set.Items[2].Message.ShouldBe("The ancestors sbt.bad, cnt.bad.x failed in this import.");
        set.Documents!.Summary.Created.ShouldBe(3);
        set.Documents.Summary.Failed.ShouldBe(1);
        var lines = set.Lines.ShouldNotBeNull();
        (lines.Lines, lines.GeneratorLines, lines.Annotations, lines.RelationUpdates).ShouldBe((5, 1, 6, 2));
        lines.AncestorsCreated.ShouldBe(["rst.made-on-the-way"]);
        lines.Summary.ShouldBeEquivalentTo(new ViewImportSummary { Content = ViewArchiveContent.Annotations, Created = 3, Skipped = 2, Failed = 1 });

        // a failure leaves the set without its record, so the next run seeds it again
        set.HasFailures.ShouldBeTrue();
        set.IsRecorded.ShouldBeFalse();
        _records.Saves.ShouldBe(0);
        run.HasFailures.ShouldBeTrue();
    }

    [Fact]
    public async Task Seed_RecordsASetSeededWithoutFailuresAndThenSkipsIt()
    {
        AddShowcase(withFailures: false);
        var request = new DataSetSeedRequest { Sets = ["showcase"], Owner = Owner };

        var first = (await Seeder().SeedAsync(request, TestContext.Current.CancellationToken)).Sets.Single();

        first.IsRecorded.ShouldBeTrue();
        var record = _records.Records.Values.ShouldHaveSingleItem();
        record.Id.ShouldBe("seed.preview.showcase");
        record.PartitionKey.ShouldBe($"{Project}.meta");
        record.Organization.ShouldBe(Organization);
        record.Version.ShouldBe(2);
        record.Hash.ShouldBe(first.Hash);
        record.Seeded.By.ShouldBe(AuditActor.System);
        (record.Documents, record.Annotations, record.Created).ShouldBe((2, 3, 5));

        var second = (await Seeder().SeedAsync(request, TestContext.Current.CancellationToken)).Sets.Single();

        second.IsAlreadySeeded.ShouldBeTrue();
        second.Documents.ShouldBeNull();
        _importer.Calls.ShouldBeEmpty();
        _bulkWriter.Calls.ShouldBeEmpty();

        // a changed file, or Again, seeds it again
        _fileSystem.AddFile(Path.Combine(Folder("showcase"), "annotations", "sbt.c.json"), new MockFileData("{}"));
        (await Seeder().SeedAsync(request, TestContext.Current.CancellationToken)).Sets.Single().IsSeeded.ShouldBeTrue();
        (await Seeder().SeedAsync(request with { Options = new DataSetSeedOptions { Again = true } }, TestContext.Current.CancellationToken))
            .Sets.Single().IsRecorded.ShouldBeTrue();
        _records.Saves.ShouldBe(3);
    }

    [Fact]
    public async Task Seed_DryRunWritesNothingAndTellsTheLaterStepsWhatTheBulkWouldCreate()
    {
        AddShowcase(withFailures: false);

        var run = await Seeder().SeedAsync(
            new DataSetSeedRequest { Sets = ["showcase"], Owner = Owner, Options = new DataSetSeedOptions { DryRun = true, Force = true } },
            TestContext.Current.CancellationToken);

        run.IsDryRun.ShouldBeTrue();
        run.Provisioning.ShouldBe(new DataSetProvisioning(true, true, true, true));
        _writes.ShouldBeEmpty();
        _records.Saves.ShouldBe(0);
        run.Sets.Single().IsRecorded.ShouldBeFalse();

        _bulkWriter.Calls.Single().Options.DryRun.ShouldBeTrue();
        _importer.Calls.ShouldAllBe(call => call.Options.DryRun && call.Options.Force);
        _importer.Calls[1].ActiveAtStart.ShouldBe(["sbt.a", "cnt.a.x", "sbt.g-1", "sbt.g-2", "rst.made-on-the-way"], ignoreOrder: true);
    }

    [Fact]
    public async Task Seed_WritesTheLinesAboveAnAnnotationFileBeforeTheFile()
    {
        AddMixed();
        _bulkWriter.AncestorsCreated = [];
        var progress = new RecordingProgress();

        var run = await Seeder().SeedAsync(
            new DataSetSeedRequest { Sets = ["mixed"], Owner = Owner, Options = new DataSetSeedOptions { AnnotationProgress = progress } },
            TestContext.Current.CancellationToken);

        // round 0: the file without a line above it, then the lines it does not hang on; round 1: the file below the
        // line rst.payments, then the line below that file; then the other documents
        _importer.Calls.Select(call => call.Files.Select(file => file.Path).ToList()).ShouldBe(
        [
            ["annotations/sbt.other.json"],
            ["annotations/unt.payments.ledger.json"],
            ["configurations/rst.payments.conf.json"],
        ]);
        _bulkWriter.Calls.Select(call => call.Annotations.Select(annotation => annotation.AnnotationKey).ToList()).ShouldBe(
        [
            ["rst.payments", "sbt.acme"],
            ["uxe.acme.payments.prod.ledger"],
        ]);
        _importer.Calls.ShouldAllBe(call => call.Overlay == _importer.Calls[0].Overlay);

        // the progress counts on over the rounds
        progress.Values.ShouldBe([2, 3]);

        var set = run.Sets.Single();
        set.Items.ShouldBeEmpty();
        var lines = set.Lines.ShouldNotBeNull();
        lines.Summary.Created.ShouldBe(3);
        lines.RelationUpdates.ShouldBe(4);
        set.IsRecorded.ShouldBeTrue();
    }

    [Fact]
    public async Task Seed_CompletesTheRelationArraysOfTheAnnotationFilesAfterTheAnnotations()
    {
        AddMixed();
        _bulkWriter.AncestorsCreated = [];
        _bulkWriter.RelationsToComplete = 3;
        var (importsBefore, bulksBefore) = (-1, -1);
        _bulkWriter.OnComplete = () => (importsBefore, bulksBefore) = (_importer.Calls.Count, _bulkWriter.Calls.Count);
        var request = new DataSetSeedRequest { Sets = ["mixed"], Owner = Owner };

        var set = (await Seeder().SeedAsync(request, TestContext.Current.CancellationToken)).Sets.Single();

        // the keys of every annotation file, after both rounds of files and lines and before the other documents
        var completion = _bulkWriter.Completions.ShouldHaveSingleItem();
        completion.Keys.ShouldBe(["sbt.other", "unt.payments.ledger"], ignoreOrder: true);
        completion.Options.DryRun.ShouldBeFalse();
        (importsBefore, bulksBefore).ShouldBe((2, 2));
        _importer.Calls.Count.ShouldBe(3);
        set.RelationsCompleted.ShouldBe(3);
        set.IsRecorded.ShouldBeTrue();

        // a dry run counts what it would complete
        var dryRun = (await Seeder().SeedAsync(request with { Options = new DataSetSeedOptions { DryRun = true, Again = true } }, TestContext.Current.CancellationToken)).Sets.Single();
        _bulkWriter.Completions.ShouldHaveSingleItem().Options.DryRun.ShouldBeTrue();
        dryRun.RelationsCompleted.ShouldBe(3);

        // a set seeded already is not read, and a set without annotation files has none to complete
        (await Seeder().SeedAsync(request, TestContext.Current.CancellationToken)).Sets.Single().IsAlreadySeeded.ShouldBeTrue();
        AddSet("lines", """{ "Organization": "fabrikam", "Project": "invoicing-suite" }""", ("annotations.jsonl", """{"AnnotationKey":"sbt.line"}"""));
        (await Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["lines"], Owner = Owner }, TestContext.Current.CancellationToken)).Sets.Single().RelationsCompleted.ShouldBe(0);
        _bulkWriter.Completions.ShouldBeEmpty();
    }

    [Fact]
    public async Task Seed_DryRunGivesEachStepWhatTheStepsBeforeWouldMakeActive()
    {
        AddMixed();

        await Seeder().SeedAsync(
            new DataSetSeedRequest { Sets = ["mixed"], Owner = Owner, Options = new DataSetSeedOptions { DryRun = true } },
            TestContext.Current.CancellationToken);

        // the bulk writer gets the keys the files would create, and the files the keys the bulk writer would create
        _bulkWriter.Calls.Count.ShouldBe(2);
        _bulkWriter.Calls[0].DryRunActiveAtStart.ShouldNotBeNull().ShouldBe(["sbt.other"]);
        _bulkWriter.Calls[1].DryRunActiveAtStart.ShouldNotBeNull().ShouldBe(["sbt.other", "rst.payments", "sbt.acme", "rst.made-on-the-way", "unt.payments.ledger"], ignoreOrder: true);
        _importer.Calls[1].ActiveAtStart.ShouldBe(["sbt.other", "rst.payments", "sbt.acme", "rst.made-on-the-way"], ignoreOrder: true);
        _records.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Seed_ALineThatCannotBeReadFailsTheFilesBelowIt()
    {
        AddSet(
            "broken",
            """{ "Organization": "fabrikam", "Project": "invoicing-suite" }""",
            ("annotations.jsonl", """{"AnnotationKey":"rst.payments","Colour":"red"}"""),
            ("annotations/unt.payments.ledger.json", "{}"));

        var run = await Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["broken"], Owner = Owner }, TestContext.Current.CancellationToken);

        // the file is imported with the line's key failed, so the importer skips it instead of creating the line's
        // annotation with defaults
        _importer.Calls.ShouldHaveSingleItem().FailedAtStart.ShouldBe(["rst.payments"]);
        _bulkWriter.Calls.ShouldBeEmpty();
        run.Sets.Single().Failures.ShouldHaveSingleItem().Line.ShouldBe(1);
        _records.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Seed_DryRunCarriesWhatTheSetsBeforeWouldWriteButNotTheirFailures()
    {
        AddSet(
            "base",
            """{ "Organization": "fabrikam", "Project": "invoicing-suite" }""",
            ("annotations/rst.x.json", "{}"),
            ("annotations/sbt.bad.json", "{}"),
            ("configurations/rst.x.conf.json", """{ "a": 1 }"""));
        AddSet(
            "side",
            """{ "Organization": "fabrikam", "Project": "invoicing-suite" }""",
            ("annotations.jsonl", """{"AnnotationKey":"unt.x.u"}"""),
            ("annotations/sbt.y.json", "{}"));
        _importer.FailingKeys.Add("sbt.bad");
        var request = new DataSetSeedRequest { Sets = ["base", "side"], Owner = Owner, Options = new DataSetSeedOptions { DryRun = true } };

        var run = await Seeder().SeedAsync(request, TestContext.Current.CancellationToken);

        run.Sets.Select(set => set.IsSeeded).ShouldBe([true, true]);
        var side = _importer.Calls[2];
        side.Files.Single().Path.ShouldBe("annotations/sbt.y.json");
        side.Overlay.ShouldNotBeSameAs(_importer.Calls[0].Overlay);
        side.ActiveAtStart.ShouldBe(["rst.x"]);
        side.ConfigurationsAtStart.ShouldBe(["rst.x"]);
        side.FailedAtStart.ShouldBeEmpty();
        _bulkWriter.Calls.Single().DryRunActiveAtStart.ShouldNotBeNull().ShouldBe(["rst.x", "sbt.y"], ignoreOrder: true);

        // a real run reads what the sets before wrote
        await Seeder().SeedAsync(request with { Options = new DataSetSeedOptions() }, TestContext.Current.CancellationToken);

        _importer.Calls[2].ActiveAtStart.ShouldBeEmpty();
        _bulkWriter.Calls.Single().DryRunActiveAtStart.ShouldBeNull();
    }

    [Fact]
    public async Task Seed_RefusesASetBeyondTheLimitsBeforeAnythingIsWritten()
    {
        AddSet("first", """{ "Organization": "fabrikam", "Project": "invoicing-suite" }""", ("annotations/sbt.first.json", "{}"));
        AddSet(
            "big",
            """{ "Organization": "fabrikam", "Project": "invoicing-suite", "DependsOn": [ "first" ] }""",
            ("annotations.jsonl", """{"$count":200001,"AnnotationKey":"sbt.g-{n}"}"""));

        var exception = await Should.ThrowAsync<DataSetException>(
            () => Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["big"], Owner = Owner }, TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("more than 200,000 annotations");

        // a document or a line larger than an item, from the sizes of the files
        var blob = new string('x', DataSetFolder.ReaderOptions.MaxDocumentBytes);
        AddSet("big-file", """{ "Organization": "fabrikam", "Project": "invoicing-suite", "DependsOn": [ "first" ] }""", ("annotations/rst.big.json", $"{{ \"Description\": \"{blob}\" }}"));
        AddSet("big-line", """{ "Organization": "fabrikam", "Project": "invoicing-suite", "DependsOn": [ "first" ] }""", ("annotations.jsonl", $"{{\"AnnotationKey\":\"rst.big\",\"Values\":{{\"blob\":\"{blob}\"}}}}"));

        (await Should.ThrowAsync<DataSetException>(
                () => Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["big-file"], Owner = Owner }, TestContext.Current.CancellationToken)))
            .Message.ShouldContain("the file 'annotations/rst.big.json' is larger than 2,097,152 bytes");
        (await Should.ThrowAsync<DataSetException>(
                () => Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["big-line"], Owner = Owner }, TestContext.Current.CancellationToken)))
            .Message.ShouldContain("a line of more than 2,097,152 bytes at line 1");

        _access.Invocations.ShouldBeEmpty();
        _importer.Calls.ShouldBeEmpty();
        _records.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Seed_UsesAnExistingProjectAsItIs()
    {
        AddShowcase(withFailures: false);
        _access.Setup(access => access.GetAccessPointAsync(Organization)).ReturnsAsync(Point(Organization, "someone-else"));
        _access.Setup(access => access.GetAccessPointAsync($"{Organization}.{Project}")).ReturnsAsync(Point($"{Organization}.{Project}", "someone-else", AccountRole.Administrator, Owner));
        _access.Setup(access => access.GetAccountAsync(Owner)).ReturnsAsync(new Account { Id = Owner, UserName = "u", Name = "n", AccessMap = new Dictionary<string, AccountRole>() });
        _views.Setup(views => views.GetViewsAsync(Organization, Project, false, true))
            .ReturnsAsync([new View { Name = "default", IsDefault = true }, new View { Name = "preview", IsRegistered = true }]);

        var run = await Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["showcase"], Owner = Owner }, TestContext.Current.CancellationToken);

        run.Provisioning.ShouldBe(new DataSetProvisioning(false, false, false, false));
        _writes.ShouldBeEmpty();
        run.Sets.Single().IsRecorded.ShouldBeTrue();
    }

    [Fact]
    public async Task Seed_RefusesAnExistingProjectTheOwnerDoesNotAdminister()
    {
        AddShowcase(withFailures: false);
        _access.Setup(access => access.GetAccessPointAsync(Organization)).ReturnsAsync(Point(Organization, "someone-else"));
        _access.Setup(access => access.GetAccessPointAsync($"{Organization}.{Project}")).ReturnsAsync(Point($"{Organization}.{Project}", "someone-else"));

        var exception = await Should.ThrowAsync<DataSetException>(
            () => Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["showcase"], Owner = Owner }, TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("is not its Administrator or Owner");
        _writes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Seed_RefusesAProjectInAnOrganizationTheOwnerDoesNotOwn()
    {
        AddShowcase(withFailures: false);
        _access.Setup(access => access.GetAccessPointAsync(Organization)).ReturnsAsync(Point(Organization, "someone-else", AccountRole.Administrator, Owner));

        var exception = await Should.ThrowAsync<DataSetException>(
            () => Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["showcase"], Owner = Owner }, TestContext.Current.CancellationToken));

        exception.Message.ShouldContain($"the owner '{Owner}' is not its Owner");
        _writes.ShouldBeEmpty();
        _importer.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Seed_RefusesABadNameBeforeAnythingIsWritten()
    {
        AddShowcase(withFailures: false);

        await Should.ThrowAsync<DataSetException>(
            () => Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["showcase"], Owner = Owner, View = "views" }, TestContext.Current.CancellationToken));

        _writes.ShouldBeEmpty();
        _access.Verify(access => access.GetAccountAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Seed_SeedsTheDependenciesFirstAndNotWhatDependsOnAFailedSet()
    {
        AddSet("base", """{ "Organization": "fabrikam", "Project": "invoicing-suite" }""", ("annotations/sbt.bad.json", "{}"));
        AddSet("top", """{ "Project": "invoicing-suite", "DependsOn": [ "base" ] }""", ("annotations/sbt.top.json", "{}"));
        _importer.FailingKeys.Add("sbt.bad");

        var run = await Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["top"], Organization = "contoso" }, TestContext.Current.CancellationToken);

        run.Target.ShouldBe(new DataSetTarget("contoso", Project, "default"));
        run.Owner.Id.ShouldBe(Constants.LEGACY_BASE_ACCOUNT_ID);
        run.Sets.Select(set => (set.Set.Name, set.IsSeeded, set.FailedDependency)).ShouldBe([("base", true, null), ("top", false, "base")]);
        run.Sets[1].HasFailures.ShouldBeTrue();
        _importer.Calls.ShouldHaveSingleItem().Organization.ShouldBe("contoso");
    }

    [Fact]
    public async Task Seed_TakesTheSetsOfTheFoldersWithoutNames()
    {
        var folder = SetFiles.Folder("own");
        SetFiles.Add(_fileSystem, folder, ("set.json", """{ "Name": "own", "Organization": "fabrikam", "Project": "invoicing-suite" }"""), ("annotations/sbt.own.json", "{}"));
        AddSet("built-in", """{ "Organization": "other", "Project": "other" }""", ("annotations/sbt.b.json", "{}"));

        var run = await Seeder().SeedAsync(new DataSetSeedRequest { Paths = [folder] }, TestContext.Current.CancellationToken);

        run.Sets.ShouldHaveSingleItem().Set.Name.ShouldBe("own");
        await Should.ThrowAsync<DataSetException>(() => Seeder().SeedAsync(new DataSetSeedRequest(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Plan_DecidesFromTheFilesAndTheOptionsAlone()
    {
        AddSet("base", """{ "Organization": "fabrikam", "Project": "invoicing-suite", "ProjectDescription": "The base.", "ViewDescription": "A base view." }""");
        AddShowcase(withFailures: false);
        AddSet("top", """{ "DependsOn": [ "base" ] }""");

        var plan = Seeder().Plan(new DataSetSeedRequest { Sets = ["top", "showcase"], Owner = Owner });

        plan.Sets.Select(set => set.Name).ShouldBe(["base", "top", "showcase"]);
        plan.Named.Select(set => set.Name).ShouldBe(["top", "showcase"]);
        plan.Target.ShouldBe(new DataSetTarget(Organization, Project, "preview"));
        plan.Owner.Id.ShouldBe(Owner);

        // a named set's descriptions before those of a dependency
        (plan.ProjectDescription, plan.ViewDescription).ShouldBe(("The invoices.", "A preview."));

        // the project, the view and a dotted organization are checked here; another organization once the provisioning
        // knows it is new
        Should.Throw<DataSetException>(() => Seeder().Plan(new DataSetSeedRequest { Sets = ["base"], Project = "Not Valid" }));
        Should.Throw<DataSetException>(() => Seeder().Plan(new DataSetSeedRequest { Sets = ["base"], View = "views" }));
        Should.Throw<DataSetException>(() => Seeder().Plan(new DataSetSeedRequest { Sets = ["base"], Organization = "fabrikam.invoicing-suite" }));
        Seeder().Plan(new DataSetSeedRequest { Sets = ["base"], Organization = "Existing Org" }).Target.Organization.ShouldBe("Existing Org");
        _access.Invocations.ShouldBeEmpty();
        _views.Invocations.ShouldBeEmpty();
    }

    [Fact]
    public async Task Seed_GivesTheProjectTheSettingsOfTheSetAfterTheProvisioningAndBeforeTheDocuments()
    {
        AddStyled("styled");
        _settings.OnSet = () => _writes.Add($"settings after {_importer.Calls.Count} imports");

        var run = await Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["styled"], Owner = Owner }, TestContext.Current.CancellationToken);

        _writes.ShouldBe([$"account {Owner} {Owner}", $"project {Organization}.{Project} {Owner} ", "settings after 0 imports"]);

        // through the service of the API, as the System caller, only while the project's settings were never set
        var write = _settings.Writes.ShouldHaveSingleItem();
        (write.Organization, write.Project).ShouldBe((Organization, Project));
        write.Condition.ShouldBe(ProjectSettingsCondition.Version(0), new ConditionComparer());
        (write.Caller.Actor, write.Caller.Channel).ShouldBe((AuditActor.System, KeyValueChannel.System));
        write.Settings.Types.Keys.ShouldBe(["rst", "sbt"]);
        (write.Settings.DefaultTimeZone, write.Settings.DateFormat).ShouldBe(("Europe/Oslo", "dd.mm.yyyy"));
        _settings.Stored[$"{Organization}.{Project}"].Version.ShouldBe(1);

        var set = run.Sets.ShouldHaveSingleItem();
        set.ProjectSettings.ShouldNotBeNull().Outcome.ShouldBe(ViewImportOutcome.Created);
        set.ProjectSettings.Settings.ShouldBeSameAs(write.Settings);
        set.Items.ShouldBeEmpty();
        set.IsRecorded.ShouldBeTrue();

        // the record counts the settings with the documents
        var record = _records.Records.Values.ShouldHaveSingleItem();
        (record.ProjectSettings, record.Documents, record.Created).ShouldBe((ViewImportOutcome.Created, 1, 2));
    }

    [Fact]
    public async Task Seed_NeverOverwritesProjectSettingsThatAreSet()
    {
        AddStyled("styled");
        var again = new DataSetSeedRequest { Sets = ["styled"], Owner = Owner, Options = new DataSetSeedOptions { Again = true } };

        // the same values at any version: Unchanged, nothing written
        _settings.Store(Organization, Project, Read(Settings), version: 2);

        var unchanged = (await Seeder().SeedAsync(again, TestContext.Current.CancellationToken)).Sets.Single();

        unchanged.ProjectSettings.ShouldNotBeNull().Outcome.ShouldBe(ViewImportOutcome.Unchanged);
        unchanged.Items.ShouldBeEmpty();
        _records.Records.Values.Single().ProjectSettings.ShouldBe(ViewImportOutcome.Unchanged);

        // other values: kept, and Skipped with DocumentExists, which is no failure
        _settings.Store(Organization, Project, Read("""{ "Types": { "sbt": { "Label": "Company" } } }"""), version: 3);

        var skipped = (await Seeder().SeedAsync(again, TestContext.Current.CancellationToken)).Sets.Single();

        var result = skipped.ProjectSettings.ShouldNotBeNull();
        (result.Outcome, result.ErrorCode).ShouldBe((ViewImportOutcome.Skipped, ErrorCodes.DocumentExists));
        result.Message.ShouldBe("The project has other settings (version 3); a seed never overwrites them.");
        var item = skipped.Items.ShouldHaveSingleItem();
        (item.Path, item.Kind, item.IsProjectSettings, item.Outcome, item.ErrorCode).ShouldBe(
            (DataSetProjectSettings.FileName, null, true, ViewImportOutcome.Skipped, ErrorCodes.DocumentExists));
        skipped.HasFailures.ShouldBeFalse();
        skipped.IsRecorded.ShouldBeTrue();
        _records.Records.Values.Single().ProjectSettings.ShouldBe(ViewImportOutcome.Skipped);

        // settings reset to the defaults were set too, at a later version
        _settings.Store(Organization, Project, new ProjectSettings(), version: 4);
        (await Seeder().SeedAsync(again, TestContext.Current.CancellationToken)).Sets.Single().ProjectSettings!.Outcome.ShouldBe(ViewImportOutcome.Skipped);

        _settings.Writes.ShouldBeEmpty();
        _settings.Stored[$"{Organization}.{Project}"].Version.ShouldBe(4);
    }

    [Fact]
    public async Task Seed_DecidesAgainWhenTheSettingsAreSetBetweenTheReadAndTheWrite()
    {
        AddStyled("styled");
        var request = new DataSetSeedRequest { Sets = ["styled"], Owner = Owner, Options = new DataSetSeedOptions { Again = true } };

        _settings.OnSet = () => _settings.Store(Organization, Project, Read(Settings), version: 1);
        (await Seeder().SeedAsync(request, TestContext.Current.CancellationToken)).Sets.Single().ProjectSettings!.Outcome.ShouldBe(ViewImportOutcome.Unchanged);

        _settings.Stored.Clear();
        _settings.OnSet = () => _settings.Store(Organization, Project, new ProjectSettings { DateFormat = "mm/dd/yyyy" }, version: 1);
        var set = (await Seeder().SeedAsync(request, TestContext.Current.CancellationToken)).Sets.Single();

        set.ProjectSettings!.Outcome.ShouldBe(ViewImportOutcome.Skipped);
        _settings.Stored[$"{Organization}.{Project}"].DateFormat.ShouldBe("mm/dd/yyyy");
    }

    [Fact]
    public async Task Seed_AFailedWriteOfTheProjectSettingsFailsTheSetButNotItsDocuments()
    {
        AddStyled("styled");
        _settings.SetFailure = new ConflictException("The project changed concurrently twice; try again.");

        var run = await Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["styled"], Owner = Owner }, TestContext.Current.CancellationToken);

        var set = run.Sets.Single();
        var result = set.ProjectSettings.ShouldNotBeNull();
        (result.Outcome, result.ErrorCode, result.Message).ShouldBe((ViewImportOutcome.Failed, ErrorCodes.Conflict, "The project changed concurrently twice; try again."));
        set.Failures.ShouldHaveSingleItem().IsProjectSettings.ShouldBeTrue();
        set.Documents!.Summary.Created.ShouldBe(1);
        set.IsRecorded.ShouldBeFalse();
        run.HasFailures.ShouldBeTrue();
        ExitCodes.Of(run).ShouldBe(ExitCodes.ERROR_SEED_FAILED);
    }

    [Fact]
    public async Task Seed_WritesTheEqualSettingsOfSeveralSetsOnce()
    {
        AddStyled("styled");
        AddStyled("restyled", Settings.Replace("Europe/Oslo", "europe/oslo"));
        var request = new DataSetSeedRequest { Sets = ["styled", "restyled"], Owner = Owner };

        // a dry run into a project it would create: Created by the first set, which the second one sees; nothing written
        _settings.Missing.Add($"{Organization}.{Project}");

        var dryRun = await Seeder().SeedAsync(request with { Options = new DataSetSeedOptions { DryRun = true } }, TestContext.Current.CancellationToken);

        dryRun.Sets.Select(set => set.ProjectSettings!.Outcome).ShouldBe([ViewImportOutcome.Created, ViewImportOutcome.Unchanged]);
        _settings.Writes.ShouldBeEmpty();
        _writes.ShouldBeEmpty();

        _settings.Missing.Clear();
        var run = await Seeder().SeedAsync(request, TestContext.Current.CancellationToken);

        run.Sets.Select(set => set.ProjectSettings!.Outcome).ShouldBe([ViewImportOutcome.Created, ViewImportOutcome.Unchanged]);
        _settings.Writes.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Seed_ADryRunDecidesFromTheStoredSettingsAndWritesNothing()
    {
        AddStyled("styled");
        var request = new DataSetSeedRequest { Sets = ["styled"], Owner = Owner, Options = new DataSetSeedOptions { DryRun = true } };

        (await Seeder().SeedAsync(request, TestContext.Current.CancellationToken)).Sets.Single().ProjectSettings!.Outcome.ShouldBe(ViewImportOutcome.Created);

        _settings.Store(Organization, Project, new ProjectSettings { DefaultTimeZone = "UTC" });
        var skipped = (await Seeder().SeedAsync(request, TestContext.Current.CancellationToken)).Sets.Single();

        skipped.ProjectSettings!.Outcome.ShouldBe(ViewImportOutcome.Skipped);
        skipped.Items.ShouldHaveSingleItem().ErrorCode.ShouldBe(ErrorCodes.DocumentExists);
        _settings.Writes.ShouldBeEmpty();
        _records.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Seed_RefusesProjectSettingsThatBreakARuleBeforeAnythingIsWritten()
    {
        AddSet("first", Manifest, ("annotations/sbt.first.json", "{}"));
        AddSet(
            "broken",
            """{ "Organization": "fabrikam", "Project": "invoicing-suite", "DependsOn": [ "first" ] }""",
            ("project-settings.json", """{ "Types": { "sbt": { "Color": "pinkish" } }, "DefaultTimeZone": "Central Europe Standard Time" }"""));

        var exception = await Should.ThrowAsync<DataSetException>(
            () => Seeder().SeedAsync(new DataSetSeedRequest { Sets = ["broken"], Owner = Owner }, TestContext.Current.CancellationToken));

        exception.Message.ShouldStartWith($"The project settings '{Path.Combine(Folder("broken"), "project-settings.json")}' are not valid (2 problems):");
        exception.Message.ShouldContain("\n  $.Types.sbt.Color: 'pinkish' is not a color of the catalog");
        exception.Message.ShouldContain("\n  $.DefaultTimeZone: 'Central Europe Standard Time' is not an IANA time zone id");
        _access.Invocations.ShouldBeEmpty();
        _importer.Calls.ShouldBeEmpty();
        _settings.Writes.ShouldBeEmpty();
        _records.Saves.ShouldBe(0);
    }

    [Fact]
    public void Plan_RefusesSetsOfOneRunWithDifferentProjectSettings()
    {
        AddStyled("styled");
        AddStyled("plain", """{ "DateFormat": "yyyy-mm-dd" }""");
        AddSet(
            "on-top",
            """{ "Organization": "fabrikam", "Project": "invoicing-suite", "DependsOn": [ "styled" ] }""",
            ("project-settings.json", """{ "DateFormat": "yyyy-mm-dd" }"""));

        // two named sets
        Should.Throw<DataSetException>(() => Seeder().Plan(new DataSetSeedRequest { Sets = ["styled", "plain"], Owner = Owner }))
            .Message.ShouldStartWith(
                $"The sets 'styled' and 'plain' carry different project settings ('{Path.Combine(Folder("styled"), "project-settings.json")}', '{Path.Combine(Folder("plain"), "project-settings.json")}')");

        // a dependency seeds into the same project
        Should.Throw<DataSetException>(() => Seeder().Plan(new DataSetSeedRequest { Sets = ["on-top"], Owner = Owner }))
            .Message.ShouldStartWith("The sets 'styled' and 'on-top' carry different project settings");

        // equal settings, and a set without any, agree
        AddStyled("same");
        AddSet("bare", Manifest, ("annotations/sbt.bare.json", "{}"));
        Seeder().Plan(new DataSetSeedRequest { Sets = ["styled", "same", "bare"], Owner = Owner }).Sets.Count.ShouldBe(3);
        _access.Invocations.ShouldBeEmpty();
    }

    private static string Folder(string name) => Path.Combine(Tool, "data-sets", name);

    private static ProjectSettings Read(string content)
    {
        var check = ProjectSettingsJson.Read(System.Text.Json.Nodes.JsonNode.Parse(content));
        check.Problems.ShouldBeEmpty();
        return check.Settings!;
    }

    private static AccessPoint Point(string key, string ownerId, AccountRole otherRole = AccountRole.None, string? other = null)
    {
        var map = new Dictionary<string, AccountRole> { [ownerId] = AccountRole.Owner };

        if (other is not null)
        {
            map[other] = otherRole;
        }

        return new AccessPoint { Key = key, AccessMap = map };
    }

    private DataSetSeeder Seeder()
    {
        _importer.Calls.Clear();
        _bulkWriter.Calls.Clear();
        _bulkWriter.Completions.Clear();

        return new DataSetSeeder(
            _fileSystem,
            new DataSetCatalog(_fileSystem, Tool),
            new DataSetProvisioner(_access.Object, _views.Object, NullLogger<DataSetProvisioner>.Instance),
            _settings,
            _importer,
            _bulkWriter,
            new DataSetKeyValueSeeder(new FakeKeyValueService(), [], Options.Create(new KeyValueOptions()), NullLogger<DataSetKeyValueSeeder>.Instance),
            _records,
            Options.Create(new BaseAccountOptions()),
            TimeProvider.System,
            NullLogger<DataSetSeeder>.Instance);
    }

    private void AddSet(string name, string manifest, params (string Path, string Content)[] files)
    {
        SetFiles.Add(_fileSystem, Folder(name), [("set.json", manifest), .. files]);
    }

    // a set with project-settings.json (Settings unless given) and an annotation file of its own
    private void AddStyled(string name, string settings = Settings)
    {
        AddSet(name, Manifest, ("project-settings.json", settings), ($"annotations/sbt.{name}.json", "{}"));
    }

    // the lines rst.payments and sbt.acme above the file unt.payments.ledger, a line below that file, a file without a
    // line above it, and a configuration
    private void AddMixed()
    {
        AddSet(
            "mixed",
            """{ "Organization": "fabrikam", "Project": "invoicing-suite" }""",
            ("annotations.jsonl", """
                                  {"AnnotationKey":"uxe.acme.payments.prod.ledger"}
                                  {"AnnotationKey":"rst.payments","Title":"Payments"}
                                  {"AnnotationKey":"sbt.acme"}
                                  """),
            ("annotations/unt.payments.ledger.json", "{}"),
            ("annotations/sbt.other.json", "{}"),
            ("configurations/rst.payments.conf.json", """{ "a": 1 }"""));
    }

    // sbt.bad fails in its file when the test says so; below it a line of annotations.jsonl and one below that
    private void AddShowcase(bool withFailures = true)
    {
        var lines = withFailures
            ? """
              {"AnnotationKey":"cnt.a.x"}
              {"AnnotationKey":"cnt.bad.x"}
              {"AnnotationKey":"exe.bad.r.x"}
              {"$count":2,"AnnotationKey":"sbt.g-{n}"}
              {"AnnotationKey":"sbt.a"}
              """
            : """
              {"AnnotationKey":"cnt.a.x"}
              {"$count":2,"AnnotationKey":"sbt.g-{n}"}
              """;

        AddSet(
            "showcase",
            """
            {
              "Version": 2,
              "Organization": "fabrikam",
              "Project": "invoicing-suite",
              "View": "preview",
              "ProjectDescription": "The invoices.",
              "ViewDescription": "A preview."
            }
            """,
            [
                ("annotations.jsonl", lines),
                ("annotations/sbt.a.json", "{}"),
                .. withFailures ? [("annotations/sbt.bad.json", "{}"), ("configurations/cnt.bad.x.conf.json", """{ "a": 1 }""")] : Array.Empty<(string, string)>(),
                ("configurations/sbt.a.conf.json", """{ "a": 1 }"""),
            ]);
    }

    // A condition by its versions (the record compares its list by reference).
    private sealed class ConditionComparer : IEqualityComparer<ProjectSettingsCondition>
    {
        public bool Equals(ProjectSettingsCondition? x, ProjectSettingsCondition? y)
        {
            return x is not null
                   && y is not null
                   && x.Any == y.Any
                   && (x.Versions is null) == (y.Versions is null)
                   && (x.Versions ?? []).SequenceEqual(y.Versions ?? []);
        }

        public int GetHashCode(ProjectSettingsCondition obj) => obj.Any.GetHashCode();
    }

    private sealed class RecordingProgress : IProgress<int>
    {
        public List<int> Values { get; } = [];

        public void Report(int value)
        {
            Values.Add(value);
        }
    }
}

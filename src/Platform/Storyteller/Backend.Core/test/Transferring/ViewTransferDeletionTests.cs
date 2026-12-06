using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Transferring;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static _42.Platform.Storyteller.Backend.Core.UnitTests.Transferring.TransferTestData;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Transferring;

// A job whose organization, project or view was deleted after it was queued fails before it reads or writes anything.
public class ViewTransferDeletionTests
{
    private readonly ManualTimeProvider _time = new(Start);
    private readonly InMemoryTransferStore _store = new();
    private readonly RecordingTransferQueue _queue = new();
    private readonly ExportReads _reads = new();
    private readonly ImportLog _imports = new();
    private readonly InMemoryArchiveStorage _storage;
    private readonly StateReader _deletion = new();
    private readonly ViewTransferService _service;

    public ViewTransferDeletionTests()
    {
        _storage = new InMemoryArchiveStorage(_time);
        _service = new ViewTransferService(
            _store,
            _storage,
            _queue,
            new FakeAnnotationService(_reads, _imports),
            new FakeSchemaService(_reads, _imports),
            new FakeTemplateService(_reads, _imports),
            new FakeConfigurationService(_reads, _imports),
            Options.Create(new ViewTransferOptions()),
            _time,
            NullLogger<ViewTransferService>.Instance,
            _deletion);
    }

    [Theory]
    [InlineData(DeletionTargetKind.View, "The view was deleted.")]
    [InlineData(DeletionTargetKind.Project, "The project was deleted.")]
    [InlineData(DeletionTargetKind.Organization, "The organization was deleted.")]
    public async Task ProcessExport_OfADeletedTarget_FailsWithoutReading(DeletionTargetKind kind, string error)
    {
        var export = await _service.StartExportAsync("acme", "main", "staging", ViewArchiveFormat.Folder, null, Actor);
        _deletion.State = StateOf(kind);

        await _service.ProcessAsync(_queue.Messages.Single(), TestContext.Current.CancellationToken);

        var failed = (await _service.GetExportAsync("acme", "main", "staging", export.Id, TestContext.Current.CancellationToken))!;
        failed.Status.ShouldBe(ViewTransferStatus.Failed);
        failed.Error.ShouldBe(error);
        failed.StartedAt.ShouldBeNull("the job never ran");
        _reads.Reads.ShouldBeEmpty();
        _storage.Archives.ShouldBeEmpty();
        _deletion.Reads.ShouldBe([("acme", "main", false)], "a job reads the state fresh");
    }

    [Fact]
    public async Task ProcessImport_IntoADeletedView_FailsWithoutWriting()
    {
        using var zip = Zip(("rst.a.conf.json", """{"a":1}"""));
        var import = await _service.StartImportAsync("acme", "main", "staging", zip, "import.zip", [], ViewImportExisting.Skip, false, false, Actor, TestContext.Current.CancellationToken);
        _deletion.State = StateOf(DeletionTargetKind.View);

        await _service.ProcessAsync(_queue.Messages.Single(), TestContext.Current.CancellationToken);

        var failed = (await _service.GetImportAsync("acme", "main", "staging", import.Id, TestContext.Current.CancellationToken))!;
        failed.Status.ShouldBe(ViewTransferStatus.Failed);
        failed.Error.ShouldBe("The view was deleted.");
        _imports.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task ProcessExport_OfAnotherViewOfTheProject_Runs()
    {
        var export = await _service.StartExportAsync("acme", "main", "default", ViewArchiveFormat.Folder, null, Actor);
        _deletion.State = StateOf(DeletionTargetKind.View);

        await _service.ProcessAsync(_queue.Messages.Single(), TestContext.Current.CancellationToken);

        (await _service.GetExportAsync("acme", "main", "default", export.Id, TestContext.Current.CancellationToken))!.Status.ShouldBe(ViewTransferStatus.Succeeded);
    }

    private static DeletionState StateOf(DeletionTargetKind kind)
    {
        var notice = new DeletionNotice
        {
            Kind = kind,
            Organization = "acme",
            Project = kind == DeletionTargetKind.Organization ? null : "main",
            View = kind == DeletionTargetKind.View ? "staging" : null,
            DeletionId = "d1",
            DeletedAt = Start,
            DeletedBy = Actor,
            PurgeAfter = Start.AddDays(14),
        };

        return kind switch
        {
            DeletionTargetKind.Organization => new DeletionState(notice, null, new Dictionary<string, DeletionNotice>()),
            DeletionTargetKind.Project => new DeletionState(null, notice, new Dictionary<string, DeletionNotice>()),
            _ => new DeletionState(null, null, new Dictionary<string, DeletionNotice> { ["staging"] = notice }),
        };
    }

    private sealed class StateReader : IDeletionStateReader
    {
        public DeletionState State { get; set; } = DeletionState.None;

        public List<(string Organization, string? Project, bool AllowCached)> Reads { get; } = [];

        public Task<DeletionState> GetStateAsync(string organization, string? project, bool allowCached, CancellationToken cancellationToken = default)
        {
            Reads.Add((organization, project, allowCached));
            return Task.FromResult(State);
        }

        public Task<IReadOnlySet<string>> GetDeletedKeysAsync(IEnumerable<string> accessPointKeys, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Binding;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.Transferring;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;

// The annotations of the stage for the platform's @annotation binding, and their patches. A patch is the platform's
// own AnnotationPatch, and whether it changed anything is decided as the Cosmos DB service decides it, by the diff of
// the audit. The revision stands for the ETag of the item: it moves only with a write that changes the annotation.
internal sealed class StageAnnotationService : IAnnotationService
{
    private readonly Dictionary<string, Annotation> _annotations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _revisions = new(StringComparer.Ordinal);
    private readonly string _organization;
    private readonly string _project;
    private readonly string _view;

    public StageAnnotationService(string organization, string project, string view)
    {
        _organization = organization;
        _project = project;
        _view = view;
    }

    public IReadOnlyList<string> Keys => _annotations.Keys.Order(StringComparer.Ordinal).ToList();

    public void Add(Annotation annotation)
    {
        _annotations.Add(annotation.AnnotationKey, annotation);
        _revisions.Add(annotation.AnnotationKey, 1);
    }

    public Annotation? Find(string key)
    {
        return _annotations.GetValueOrDefault(key);
    }

    public Annotation Get(string key)
    {
        return Find(key)
            ?? throw new NotFoundException($"The annotation '{key}' does not exist.", ErrorCodes.AnnotationNotFound);
    }

    public int GetRevision(string key)
    {
        Get(key);
        return _revisions[key];
    }

    public bool Patch(string key, AnnotationPatch patch)
    {
        var before = Get(key);
        var after = patch.Apply(before);

        if (AnnotationAuditDiff.Compute(before, after, new AnnotationAuditOptions().MaxValueLength).IsEmpty)
        {
            return false;
        }

        _annotations[key] = after;
        _revisions[key]++;
        return true;
    }

    public Task<bool> ExistAnnotationAsync(FullKey fullKey)
    {
        return Task.FromResult(FindOnStage(fullKey) is not null);
    }

    public Task<Annotation?> GetAnnotationAsync(FullKey fullKey)
    {
        return Task.FromResult(FindOnStage(fullKey));
    }

    public Task<MarkedRead<Annotation>> GetAnnotationWithMarkerAsync(FullKey fullKey)
    {
        var annotation = FindOnStage(fullKey);
        var marker = annotation is null ? BindingDependency.Absent : $"\"{_revisions[annotation.AnnotationKey]}\"";
        return Task.FromResult(new MarkedRead<Annotation>(annotation, marker));
    }

    public Task<Annotation?> GetDeletedAnnotationAsync(FullKey fullKey) => throw NotOnStage();

    public Task<IReadOnlyList<Annotation>> FindDeletedAnnotationsAsync(string organization, string project, string view, IReadOnlyCollection<AnnotationKey> keys) => throw NotOnStage();

    public Task<AnnotationsResponse> GetAnnotationsAsync(AnnotationsRequest request) => throw NotOnStage();

    public Task<IReadOnlyList<Annotation>> GetViewAnnotationsAsync(string organization, string project, string view, CancellationToken cancellationToken = default) => throw NotOnStage();

    public Task<AnnotationsResponse> GetDeletedAnnotationsAsync(string organization, string project, string view, bool rootsOnly = true, string? deletionId = null, string? continuationToken = null) => throw NotOnStage();

    public Task<Annotation> SetAnnotationAsync(string organization, Annotation annotation, AuditActor actor) => throw NotOnStage();

    public Task<IEnumerable<Annotation>> CreateAnnotationAsync(string organization, Annotation annotation, AuditActor actor) => throw NotOnStage();

    public Task UpdateAnnotationAsync(string organization, Annotation annotation, AuditActor actor) => throw NotOnStage();

    public Task<IEnumerable<Annotation>> CreateAnnotationsAsync(string organization, IEnumerable<Annotation> annotations, AuditActor actor) => throw NotOnStage();

    public Task<IEnumerable<Annotation>> CreateAnnotationsFromStringAsync(string organization, string project, string view, IEnumerable<string> annotations, AuditActor actor) => throw NotOnStage();

    public Task<AnnotationDeletionResult> DeleteAnnotationAsync(FullKey fullKey, AuditActor actor) => throw NotOnStage();

    public Task<AnnotationRestoreResult> RestoreAnnotationsAsync(string organization, string project, string view, IReadOnlyCollection<AnnotationKey> keys, AuditActor actor, bool includeDescendants = true) => throw NotOnStage();

    public Task<AnnotationPurgeResult> PurgeAnnotationAsync(FullKey fullKey, AuditActor actor) => throw NotOnStage();

    public Task<AnnotationHistory?> GetAnnotationHistoryAsync(FullKey fullKey) => throw NotOnStage();

    public Task<IReadOnlySet<string>> FindActiveAnnotationKeysAsync(string organization, string project, string view, IReadOnlyCollection<AnnotationKey> keys, CancellationToken cancellationToken = default) => throw NotOnStage();

    public Task<ViewImportResult> ImportAnnotationAsync(FullKey key, JObject content, ViewImportOptions options, ViewImportOverlay overlay) => throw NotOnStage();

    private static NotSupportedException NotOnStage()
    {
        return new NotSupportedException("The stage holds the annotations for the bindings and their patches only.");
    }

    // An annotation of another organization, project or view does not exist on the stage.
    private Annotation? FindOnStage(FullKey fullKey)
    {
        var isOnStage = string.Equals(fullKey.OrganizationName, _organization, StringComparison.Ordinal)
                        && string.Equals(fullKey.ProjectName, _project, StringComparison.Ordinal)
                        && string.Equals(fullKey.ViewName, _view, StringComparison.Ordinal);

        return isOnStage ? Find(fullKey.Annotation.ToString()) : null;
    }
}

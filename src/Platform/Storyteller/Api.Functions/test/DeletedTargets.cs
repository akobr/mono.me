using System.Collections.Concurrent;

using _42.Platform.Storyteller.Deleting;

using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The reader of deletion stamps of a test: the organizations, projects and views it deletes, and every read, in order. As
// the store, an organization's stamp makes its projects deleted too, the stamp of the organization wins ("ancestor
// first"), and a dotted organization is a missing one. Ambient is a reader of one shared set of services (the tenant
// world) that answers with the deletions of the test's own async flow (Current), and with nothing deleted outside of one.
internal sealed class DeletedTargets : IDeletionStateReader
{
    public static readonly DateTimeOffset DeletedAt = new(2026, 12, 6, 9, 30, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset PurgeAfter = DeletedAt.AddDays(14);

    public static readonly AuditActor DeletedBy = AuditActor.Account("account-of-the-deletion", "Olga");

    private static readonly AsyncLocal<DeletedTargets?> CurrentTargets = new();

    private readonly HashSet<string> _organizations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _projects = new(StringComparer.Ordinal);
    private readonly HashSet<(string Project, string View)> _views = [];
    private readonly ConcurrentQueue<DeletionRead> _reads = new();
    private readonly ConcurrentQueue<string> _keyReads = new();

    public static IDeletionStateReader Ambient { get; } = new AmbientReader();

    // The deletions of the current async flow, which Ambient answers with.
    public static DeletedTargets? Current
    {
        get => CurrentTargets.Value;
        set => CurrentTargets.Value = value;
    }

    // Every read of a state, in order.
    public IReadOnlyList<DeletionRead> Reads => [.. _reads];

    // Every key asked for by GetDeletedKeysAsync, in order.
    public IReadOnlyList<string> KeyReads => [.. _keyReads];

    public static DeletionNotice Notice(DeletionTargetKind kind, string organization, string? project = null, string? view = null)
    {
        return new DeletionNotice
        {
            Kind = kind,
            Organization = organization,
            Project = project,
            View = view,
            DeletionId = $"del{(int)kind}{organization.Length}{project?.Length ?? 0}{view?.Length ?? 0}",
            DeletedAt = DeletedAt,
            DeletedBy = DeletedBy,
            PurgeAfter = PurgeAfter,
        };
    }

    public DeletedTargets Organization(string organization)
    {
        _organizations.Add(organization);
        return this;
    }

    public DeletedTargets Project(string organization, string project)
    {
        _projects.Add($"{organization}.{project}");
        return this;
    }

    public DeletedTargets View(string organization, string project, string view)
    {
        _views.Add(($"{organization}.{project}", view));
        return this;
    }

    // The services of a request that reads its stamps from this reader.
    public IServiceProvider Services()
    {
        return new ServiceCollection().AddSingleton<IDeletionStateReader>(this).BuildServiceProvider();
    }

    public Task<DeletionState> GetStateAsync(string organization, string? project, bool allowCached, CancellationToken cancellationToken = default)
    {
        _reads.Enqueue(new DeletionRead(organization, project, allowCached));
        return Task.FromResult(StateOf(organization, project));
    }

    public Task<IReadOnlySet<string>> GetDeletedKeysAsync(IEnumerable<string> accessPointKeys, CancellationToken cancellationToken = default)
    {
        var deleted = new HashSet<string>(StringComparer.Ordinal);

        foreach (var key in accessPointKeys)
        {
            _keyReads.Enqueue(key);
            var segments = key.Split('.', 2);

            if (_organizations.Contains(segments[0]) || (segments.Length == 2 && _projects.Contains(key)))
            {
                deleted.Add(key);
            }
        }

        return Task.FromResult<IReadOnlySet<string>>(deleted);
    }

    private DeletionState StateOf(string organization, string? project)
    {
        // As the store (CosmosDeletionStateReader): an organization's name never holds a dot, so a dotted one (from a
        // route) is a missing organization with nothing deleted, never the points of another target.
        if (organization.Contains('.', StringComparison.Ordinal))
        {
            return new DeletionState(null, null, new Dictionary<string, DeletionNotice>(StringComparer.Ordinal))
            {
                OrganizationExists = false,
                ProjectExists = project is null,
            };
        }

        var projectKey = project is null ? null : $"{organization}.{project}";
        var views = projectKey is null
            ? new Dictionary<string, DeletionNotice>(StringComparer.Ordinal)
            : _views
                .Where(view => view.Project == projectKey)
                .ToDictionary(view => view.View, view => Notice(DeletionTargetKind.View, organization, project, view.View), StringComparer.Ordinal);

        return new DeletionState(
            _organizations.Contains(organization) ? Notice(DeletionTargetKind.Organization, organization) : null,
            projectKey is not null && _projects.Contains(projectKey) ? Notice(DeletionTargetKind.Project, organization, project) : null,
            views);
    }

    private sealed class AmbientReader : IDeletionStateReader
    {
        public Task<DeletionState> GetStateAsync(string organization, string? project, bool allowCached, CancellationToken cancellationToken = default)
        {
            return Current?.GetStateAsync(organization, project, allowCached, cancellationToken) ?? Task.FromResult(DeletionState.None);
        }

        public Task<IReadOnlySet<string>> GetDeletedKeysAsync(IEnumerable<string> accessPointKeys, CancellationToken cancellationToken = default)
        {
            return Current?.GetDeletedKeysAsync(accessPointKeys, cancellationToken) ?? DeletionStateReader.None.GetDeletedKeysAsync(accessPointKeys, cancellationToken);
        }
    }
}

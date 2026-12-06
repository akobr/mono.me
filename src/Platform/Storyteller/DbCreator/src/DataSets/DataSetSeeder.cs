using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.DbCreator.Configuration;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.Transferring;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.DbCreator.DataSets;

// Seeds data sets into one target through the services of the API, as the System actor and with Existing = Skip: what
// exists stays, what is missing is created, so a run again or after a stop completes what is missing. That holds for
// the project settings too: a set's settings are written only into a project whose settings were never set. Writes
// nothing to the console; the result tells what happened.
public sealed class DataSetSeeder
{
    private readonly IFileSystem _fileSystem;
    private readonly DataSetCatalog _catalog;
    private readonly DataSetProvisioner _provisioner;
    private readonly IProjectSettingsService _projectSettings;
    private readonly IViewImporter _importer;
    private readonly IAnnotationBulkWriter _bulkWriter;
    private readonly DataSetKeyValueSeeder _keyValues;
    private readonly IDataSetSeedRecordStore _records;
    private readonly BaseAccountOptions _baseAccount;
    private readonly TimeProvider _time;
    private readonly ILogger<DataSetSeeder> _logger;

    public DataSetSeeder(
        IFileSystem fileSystem,
        DataSetCatalog catalog,
        DataSetProvisioner provisioner,
        IProjectSettingsService projectSettings,
        IViewImporter importer,
        IAnnotationBulkWriter bulkWriter,
        DataSetKeyValueSeeder keyValues,
        IDataSetSeedRecordStore records,
        IOptions<BaseAccountOptions> baseAccount,
        TimeProvider time,
        ILogger<DataSetSeeder> logger)
    {
        _fileSystem = fileSystem;
        _catalog = catalog;
        _provisioner = provisioner;
        _projectSettings = projectSettings;
        _importer = importer;
        _bulkWriter = bulkWriter;
        _keyValues = keyValues;
        _records = records;
        _baseAccount = baseAccount.Value;
        _time = time;
        _logger = logger;
    }

    // Resolves the sets, the target and the owner, makes the target exist, then seeds every set after its
    // dependencies. A set that depends on a set with failures is not seeded. DataSetException for wrong input, before
    // anything is written; the containers must exist (CoreDbStructureBuilder.EnsureDataContainersAsync).
    public async Task<DataSetRunResult> SeedAsync(DataSetSeedRequest request, CancellationToken cancellationToken = default)
    {
        return await SeedAsync(Plan(request), request.Options, cancellationToken);
    }

    // The sets, the target and the owner of a request, from the files and the options alone, so wrong input is
    // refused before the database is touched. DataSetException for wrong input.
    public DataSetSeedPlan Plan(DataSetSeedRequest request)
    {
        var catalog = _catalog.GetSets(request.Paths);
        var names = request.Sets.Count > 0
            ? request.Sets.Select(name => name.Trim()).Distinct(StringComparer.Ordinal).ToList()
            : catalog.Where(set => set.Source == DataSetSource.Path).Select(set => set.Name).ToList();

        if (names.Count == 0)
        {
            throw new DataSetException("No set to seed: name the sets, or give the folders of sets.");
        }

        var sets = DataSetCatalog.Resolve(catalog, names);
        var named = names.Select(name => sets.First(set => set.Name == name)).ToList();
        var target = DataSetTarget.Resolve(named, request.Organization, request.Project, request.View);
        var owner = DataSetOwner.Resolve(request.Owner, _baseAccount);

        // the project, the view and a dotted organization now; the organization when the provisioning knows whether it
        // is new
        target.EnsureNames(isNewOrganization: false);

        // the limits of every set's files and of its annotations.jsonl, without reading the documents or expanding a
        // generator, its key-values.json with the levels the tool can encrypt, and the rules of its project-settings.json,
        // so a set beyond them is refused before the target is provisioned and the sets before it are seeded
        var settings = new List<(DataSet Set, DataSetProjectSettings Settings)>();

        foreach (var set in sets)
        {
            DataSetFolder.Validate(_fileSystem, set.Folder);
            DataSetAnnotationLinesReader.CountAnnotations(_fileSystem, set.Folder);

            if (DataSetKeyValues.Read(_fileSystem, set.Folder) is { } pairs)
            {
                _keyValues.EnsureSeedable(set, pairs, request.Options.PublicPairsOnly);
            }

            if (DataSetProjectSettings.Read(_fileSystem, set.Folder) is { } setSettings)
            {
                settings.Add((set, setSettings));
            }
        }

        // every set of the run, a dependency too, seeds into one project, so their settings must be one: the first set
        // writes them, and the later ones find them Unchanged
        DataSetProjectSettings.Agree(settings);

        // the descriptions of the named sets first: a dependency such as core is not what the project is about
        var described = named.Concat(sets.Except(named)).Select(set => set.Manifest).ToList();

        return new DataSetSeedPlan(
            sets,
            named,
            target,
            owner,
            described.Select(manifest => manifest.ProjectDescription).FirstOrDefault(description => description is not null),
            described.Select(manifest => manifest.ViewDescription).FirstOrDefault(description => description is not null));
    }

    // Makes the plan's target exist, then seeds its sets in order. DataSetException for a name of the target that
    // breaks the rules or an organization the owner does not own, before anything is written.
    public async Task<DataSetRunResult> SeedAsync(DataSetSeedPlan plan, DataSetSeedOptions options, CancellationToken cancellationToken = default)
    {
        var target = plan.Target;
        var provisioning = await _provisioner.ProvisionAsync(
            target,
            plan.Owner,
            plan.ProjectDescription,
            plan.ViewDescription,
            options.DryRun,
            cancellationToken);

        var results = new List<DataSetSeedResult>(plan.Sets.Count);
        var failed = new HashSet<string>(StringComparer.Ordinal);

        // a dry run stores nothing, so each set starts from what the sets before it would have written
        var written = options.DryRun ? new DryRunWrites() : null;
        var writtenPairs = options.DryRun ? new Dictionary<string, KeyValueDocumentItem>(StringComparer.Ordinal) : null;

        foreach (var set in plan.Sets)
        {
            var failedDependency = set.Manifest.DependsOn.FirstOrDefault(failed.Contains);

            if (failedDependency is not null)
            {
                _logger.LogInformation("The set {Set} is not seeded: the set {Dependency} it depends on failed.", set.Name, failedDependency);
                results.Add(new DataSetSeedResult { Set = set, FailedDependency = failedDependency });
                failed.Add(set.Name);
                continue;
            }

            var result = await SeedSetAsync(set, target, options, written, writtenPairs, cancellationToken);
            results.Add(result);

            if (result.HasFailures)
            {
                failed.Add(set.Name);
            }
        }

        return new DataSetRunResult(target, plan.Owner, provisioning, results, options.DryRun);
    }

    // One set into a target that exists: the project settings of project-settings.json (SeedProjectSettingsAsync), the
    // annotation files (ancestors first) and the annotations of annotations.jsonl in bulk, in rounds so that neither
    // creates an annotation of the other with defaults (GetRounds), the relation arrays of the files completed (what an
    // earlier run that stopped left out), the pairs of key-values.json, then the schemas, templates and configurations,
    // the documents all with one overlay, so each
    // step sees what the earlier ones made active or failed (also in a dry run). The record is written after a seed
    // without failures; a set whose record has its version and hash is not read further, unless Again.
    public Task<DataSetSeedResult> SeedSetAsync(DataSet set, DataSetTarget target, DataSetSeedOptions options, CancellationToken cancellationToken = default)
    {
        return SeedSetAsync(set, target, options, null, null, cancellationToken);
    }

    private static bool IsAnnotation(ViewArchiveFile file)
    {
        return file.Kind == ViewDocumentKind.Annotation;
    }

    private static DataSetSeedItem ToItem(ViewArchiveFile file, ViewImportResult result)
    {
        return new DataSetSeedItem
        {
            Path = file.Path,
            Kind = file.Kind,
            AnnotationType = file.AnnotationType,
            AnnotationKey = file.AnnotationKey?.ToString(),
            Outcome = result.Outcome,
            ErrorCode = result.ErrorCode,
            Message = result.Message,
            Warnings = result.Warnings,
        };
    }

    private static bool IsListed(ViewImportResult result)
    {
        return IsListed(result.Outcome);
    }

    private static bool IsListed(ViewImportOutcome outcome)
    {
        return outcome is not (ViewImportOutcome.Created or ViewImportOutcome.Unchanged);
    }

    // What the importer's overlay tracks of a failed annotation: what hangs on it is DependencyFailed. A duplicate
    // changes nothing, its first occurrence counts.
    private static bool IsFailedAnnotation(ViewImportResult result)
    {
        return result.ErrorCode != ErrorCodes.DuplicateFile
               && (result.Outcome == ViewImportOutcome.Failed || result.ErrorCode == ErrorCodes.DependencyFailed);
    }

    private static ViewImportResult DependencyFailed(AnnotationKey key, IReadOnlyList<string> failed)
    {
        var ancestors = failed.Where(failedKey => failedKey != key.ToString()).ToList();

        return new ViewImportResult(
            ViewImportOutcome.Skipped,
            ErrorCode: ErrorCodes.DependencyFailed,
            Message: ancestors.Count switch
            {
                0 => $"The annotation {key} failed in this import.",
                1 => $"The ancestor {ancestors[0]} failed in this import.",
                _ => $"The ancestors {string.Join(", ", ancestors)} failed in this import.",
            });
    }

    // A seed never overwrites or merges project settings: a project whose settings were never set (version 0) gets the
    // set's, one with the same values keeps them (Unchanged), and one with other values keeps them too (Skipped).
    private static DataSetProjectSettingsResult DecideProjectSettings(ProjectSettings settings, ProjectSettings stored)
    {
        if (ProjectSettingsRules.SameValues(settings, stored))
        {
            return new DataSetProjectSettingsResult(settings, ViewImportOutcome.Unchanged);
        }

        return stored.Version == 0
            ? new DataSetProjectSettingsResult(settings, ViewImportOutcome.Created)
            : new DataSetProjectSettingsResult(
                settings,
                ViewImportOutcome.Skipped,
                ErrorCodes.DocumentExists,
                $"The project has other settings (version {stored.Version.ToString(CultureInfo.InvariantCulture)}); a seed never overwrites them.");
    }

    private static DataSetSeedItem ToItem(DataSetProjectSettingsResult result)
    {
        return new DataSetSeedItem
        {
            Path = DataSetProjectSettings.FileName,
            Outcome = result.Outcome,
            ErrorCode = result.ErrorCode,
            Message = result.Message,
        };
    }

    private static DataSetSeedRecord CreateRecord(
        DataSet set,
        DataSetTarget target,
        string hash,
        DataSetProjectSettingsResult? settings,
        ViewImportTally documents,
        DataSetLinesResult? lines,
        DataSetKeyValuesResult? keyValues,
        DateTimeOffset seeded)
    {
        var total = documents.Summary;
        var bulk = lines?.Summary ?? new ViewImportSummary();
        var pairs = keyValues?.Summary ?? new ViewImportSummary();
        var outcome = settings?.Outcome;

        return new DataSetSeedRecord
        {
            Organization = target.Organization,
            PartitionKey = DataSetSeedRecord.GetPartitionKey(target.Project),
            Set = set.Name,
            View = target.View,
            Version = set.Manifest.Version,
            Hash = hash,
            Seeded = AuditStamp.Of(AuditActor.System, seeded),
            ProjectSettings = outcome,
            Documents = documents.Total,
            Annotations = lines?.Annotations ?? 0,
            KeyValues = keyValues?.Pairs ?? 0,
            Created = total.Created + bulk.Created + pairs.Created + (outcome == ViewImportOutcome.Created ? 1 : 0),
            Updated = total.Updated + bulk.Updated + pairs.Updated,
            Unchanged = total.Unchanged + bulk.Unchanged + pairs.Unchanged + (outcome == ViewImportOutcome.Unchanged ? 1 : 0),
            Skipped = total.Skipped + bulk.Skipped + pairs.Skipped + (outcome == ViewImportOutcome.Skipped ? 1 : 0),
            Warnings = total.Warnings + bulk.Warnings,
        };
    }

    // What one overlay says the view will hold, added to another: the active annotations, the schemas and the
    // configurations, not the failures (a set that depends on a failed set is not seeded at all).
    private static void AddWritten(ViewImportOverlay from, ViewImportOverlay to)
    {
        foreach (var key in from.ActiveAnnotations)
        {
            to.AddActiveAnnotation(AnnotationKey.Parse(key), from.RecreatedAnnotations.Contains(key));
        }

        foreach (var (key, schema) in from.Schemas)
        {
            to.SetSchema(key, schema);
        }

        foreach (var (key, document) in from.Configurations)
        {
            to.SetConfiguration(AnnotationKey.Parse(key), document);
        }
    }

    // A line that could not be read is Failed, and its key fails what hangs on it, the files below it included, unless
    // the line is a duplicate, whose first occurrence counts. The other lines are decided later (null).
    private static ViewImportResult?[] FailUnreadableLines(IReadOnlyList<DataSetAnnotationLine> annotations, ViewImportOverlay overlay)
    {
        var results = new ViewImportResult?[annotations.Count];

        for (var index = 0; index < annotations.Count; index++)
        {
            var annotation = annotations[index];

            if (annotation.Annotation is not null)
            {
                continue;
            }

            var result = new ViewImportResult(ViewImportOutcome.Failed, ErrorCode: annotation.ErrorCode, Message: annotation.Message);
            results[index] = result;

            if (annotation.Key is not null && IsFailedAnnotation(result))
            {
                overlay.AddFailedAnnotation(annotation.Key);
            }
        }

        return results;
    }

    // The round of every annotation file and of every line still to send. A file comes after the lines that are its
    // ancestors, and a line after the files that are its ancestors: both a file and the bulk writer create a missing
    // ancestor with defaults, and Skip would then keep the defaults over the line or the file of that key. A round
    // imports its files, then writes its lines; ancestors of the same source share a round, as the importer and the
    // bulk writer both take ancestors first. Without a line above a file, every annotation is in round 0.
    private static (int[] Files, int[] Lines) GetRounds(
        IReadOnlyList<ViewArchiveFile> files,
        IReadOnlyList<DataSetAnnotationLine> annotations,
        IReadOnlyList<ViewImportResult?> results)
    {
        var fileRounds = new int[files.Count];
        var lineRounds = new int[annotations.Count];
        var placed = new Dictionary<string, (bool IsFile, int Round)>(StringComparer.Ordinal);
        var keyed = files
            .Select((file, index) => (Key: file.AnnotationKey, IsFile: true, Index: index))
            .Concat(annotations
                .Select((annotation, index) => (Key: annotation.Key, IsFile: false, Index: index))
                .Where(line => results[line.Index] is null))
            .Where(item => item.Key is not null)
            .Select(item => (Key: item.Key!, item.IsFile, item.Index))
            .OrderBy(item => item.Key.GetDepth());

        foreach (var (key, isFile, index) in keyed)
        {
            var round = 0;

            foreach (var ancestor in key.GetAllAncestorKeys())
            {
                if (placed.TryGetValue(ancestor.ToString(), out var above))
                {
                    round = Math.Max(round, isFile && !above.IsFile ? above.Round + 1 : above.Round);
                }
            }

            placed.TryAdd(key.ToString(), (isFile, round));

            if (isFile)
            {
                fileRounds[index] = round;
            }
            else
            {
                lineRounds[index] = round;
            }
        }

        return (fileRounds, lineRounds);
    }

    // The outcomes of annotations.jsonl in line order: the counts, and an item per listed outcome.
    private static DataSetLinesResult CompleteLines(DataSetAnnotationLines lines, IReadOnlyList<ViewImportResult?> results, BulkTotals totals, List<DataSetSeedItem> items)
    {
        var annotations = lines.Annotations;

        // the counts only: the items of a large set would be every created annotation
        var tally = new ViewImportTally([ViewArchiveContent.Annotations], annotations.Count, maxItems: 0);

        for (var index = 0; index < annotations.Count; index++)
        {
            var annotation = annotations[index];
            var result = results[index]!;
            var file = new ViewArchiveFile
            {
                Path = DataSetAnnotationLinesReader.FileName,
                Kind = ViewDocumentKind.Annotation,
                AnnotationKey = annotation.Key,
            };

            tally.Add(file, result);

            if (IsListed(result))
            {
                items.Add(ToItem(file, result) with { Line = annotation.Line });
            }
        }

        return new DataSetLinesResult(
            lines.Lines,
            lines.GeneratorLines,
            annotations.Count,
            tally.Summaries[0],
            totals.AncestorsCreated,
            totals.RelationUpdates);
    }

    // written: in a dry run of several sets, what the sets before this one would have written; this set's overlay and
    // project settings start from it, and it gets what this set would write. writtenPairs: the same for the pairs, by
    // normalized key.
    private async Task<DataSetSeedResult> SeedSetAsync(
        DataSet set,
        DataSetTarget target,
        DataSetSeedOptions options,
        DryRunWrites? written,
        Dictionary<string, KeyValueDocumentItem>? writtenPairs,
        CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();
        var hash = DataSetFolder.ComputeHash(_fileSystem, set.Folder);
        var record = await _records.GetAsync(target, set.Name, cancellationToken);

        if (!options.Again && record is not null && record.Version == set.Manifest.Version && record.Hash == hash)
        {
            _logger.LogInformation("The set {Set} is seeded in {Target} already (version {Version}).", set.Name, target, record.Version);
            return new DataSetSeedResult { Set = set, Hash = hash, IsAlreadySeeded = true, Elapsed = _time.GetElapsedTime(started) };
        }

        _logger.LogInformation("Seeding the set {Set} (version {Version}) into {Target}.", set.Name, set.Manifest.Version, target);

        var content = DataSetContent.Read(_fileSystem, set.Folder, target);
        var importOptions = new ViewImportOptions
        {
            Actor = AuditActor.System,
            Existing = ViewImportExisting.Skip,
            Force = options.Force,
            DryRun = options.DryRun,
        };
        var overlay = new ViewImportOverlay();

        if (written is not null)
        {
            AddWritten(written.View, overlay);
        }

        var items = new List<DataSetSeedItem>();
        DataSetProjectSettingsResult? settings = null;

        // the project first: it does not depend on the documents
        if (content.ProjectSettings is { } setSettings)
        {
            settings = await SeedProjectSettingsAsync(target, setSettings, options, written, cancellationToken);

            if (IsListed(settings.Outcome))
            {
                items.Add(ToItem(settings));
            }
        }

        var documents = new ViewImportTally(
            null,
            content.Documents.Files.Count,
            content.Documents.IgnoredFiles,
            content.Documents.ExcludedFiles);
        var files = content.Documents.Files.Where(IsAnnotation).ToList();
        var annotations = content.Lines?.Annotations ?? [];
        var results = FailUnreadableLines(annotations, overlay);
        var (fileRounds, lineRounds) = GetRounds(files, annotations, results);
        var rounds = fileRounds.Concat(lineRounds).DefaultIfEmpty(0).Max() + 1;
        var totals = new BulkTotals();

        for (var round = 0; round < rounds; round++)
        {
            var current = round;
            var roundFiles = files.Where((_, index) => fileRounds[index] == current).ToList();
            await ImportAsync(target, roundFiles, importOptions, overlay, documents, items, cancellationToken);

            var roundLines = Enumerable.Range(0, annotations.Count).Where(index => results[index] is null && lineRounds[index] == current).ToList();
            await WriteLinesAsync(target, annotations, results, roundLines, options, overlay, totals, cancellationToken);
        }

        var relationsCompleted = await CompleteRelationsAsync(target, files, options, cancellationToken);
        var lines = content.Lines is null ? null : CompleteLines(content.Lines, results, totals, items);

        // the pairs before the configurations that bind them
        var keyValues = content.KeyValues is null
            ? null
            : await _keyValues.SeedAsync(target, content.KeyValues, options.DryRun, options.PublicPairsOnly, items, writtenPairs, cancellationToken);
        await ImportAsync(target, content.Documents.Files.Where(file => !IsAnnotation(file)).ToList(), importOptions, overlay, documents, items, cancellationToken);

        if (written is not null)
        {
            AddWritten(overlay, written.View);
        }

        var isRecorded = false;

        // a set whose Standard pairs --public-pairs-only skipped is not complete, so a seed with a vault adds them
        if (!options.DryRun
            && items.All(item => item.Outcome != ViewImportOutcome.Failed && item.ErrorCode != DataSetKeyValueSeeder.PublicPairsOnly))
        {
            await _records.SaveAsync(CreateRecord(set, target, hash, settings, documents, lines, keyValues, _time.GetUtcNow()), cancellationToken);
            isRecorded = true;
        }

        var result = new DataSetSeedResult
        {
            Set = set,
            Hash = hash,
            ProjectSettings = settings,
            Documents = documents,
            Lines = lines,
            KeyValues = keyValues,
            Items = items,
            RelationsCompleted = relationsCompleted,
            IsRecorded = isRecorded,
            Elapsed = _time.GetElapsedTime(started),
        };

        _logger.LogInformation(
            "Seeded the set {Set} into {Target} in {Elapsed}: {Failed} failed, recorded: {IsRecorded}.",
            set.Name,
            target,
            result.Elapsed,
            result.Failures.Count(),
            isRecorded);
        return result;
    }

    // The settings of the set's project-settings.json into the target's project, decided against what the project has
    // (DecideProjectSettings) and written through the service of the API as the System caller, on the condition that
    // they are still at version 0; when someone stores settings between the read and the write, the outcome is decided
    // again from those. A dry run decides from what the sets before it would have written and writes nothing; a project
    // that it would create has no settings. A write that fails is Failed with its error code.
    private async Task<DataSetProjectSettingsResult> SeedProjectSettingsAsync(
        DataSetTarget target,
        DataSetProjectSettings file,
        DataSetSeedOptions options,
        DryRunWrites? written,
        CancellationToken cancellationToken)
    {
        var settings = file.Settings;
        DataSetProjectSettingsResult result;

        try
        {
            var stored = written?.ProjectSettings ?? await ReadProjectSettingsAsync(target, options.DryRun, cancellationToken);
            result = DecideProjectSettings(settings, stored);

            if (result.Outcome == ViewImportOutcome.Created && !options.DryRun)
            {
                try
                {
                    await _projectSettings.SetAsync(
                        target.Organization,
                        target.Project,
                        settings,
                        ProjectSettingsCondition.Version(0),
                        KeyValueCaller.System(),
                        cancellationToken);
                }
                catch (ProjectSettingsPreconditionFailedException)
                {
                    // no longer at version 0, so Unchanged or kept
                    result = DecideProjectSettings(settings, await _projectSettings.GetAsync(target.Organization, target.Project, cancellationToken));
                }
            }
        }
        catch (StorytellerException exception)
        {
            result = new DataSetProjectSettingsResult(settings, ViewImportOutcome.Failed, exception.ErrorCode, exception.Message);
        }

        if (written is not null && result.Outcome == ViewImportOutcome.Created)
        {
            written.ProjectSettings = settings with { Version = 1 };
        }

        _logger.LogInformation(
            "The project settings of {File} in {Target}: {Outcome} {ErrorCode}.",
            file.Path,
            target,
            result.Outcome,
            result.ErrorCode);
        return result;
    }

    // The project's settings, the defaults (version 0) when it has none; in a dry run also for a project that does not
    // exist, which the dry run did not create.
    private async Task<ProjectSettings> ReadProjectSettingsAsync(DataSetTarget target, bool isDryRun, CancellationToken cancellationToken)
    {
        try
        {
            return await _projectSettings.GetAsync(target.Organization, target.Project, cancellationToken);
        }
        catch (NotFoundException) when (isDryRun)
        {
            return new ProjectSettings();
        }
    }

    private async Task ImportAsync(
        DataSetTarget target,
        IReadOnlyList<ViewArchiveFile> files,
        ViewImportOptions options,
        ViewImportOverlay overlay,
        ViewImportTally tally,
        List<DataSetSeedItem> items,
        CancellationToken cancellationToken)
    {
        if (files.Count == 0)
        {
            return;
        }

        await foreach (var (file, result) in _importer.ImportAsync(target.Organization, target.Project, target.View, files, options, overlay, cancellationToken))
        {
            tally.Add(file, result);

            if (IsListed(result))
            {
                items.Add(ToItem(file, result));
            }
        }
    }

    // The keys of the annotation files, and their ancestors, in the relation arrays of their active parents. An import
    // finds an annotation it created before Unchanged without a look at its parents, so a run that stopped between the
    // create of a file and its last wave (a crash, a stop, a request that failed) would otherwise leave a parent without
    // the name for good, recorded by the next run; the bulk writer repairs the arrays of the lines itself. Returns the
    // parents completed (in a dry run: to complete), from what is stored.
    private async Task<int> CompleteRelationsAsync(
        DataSetTarget target,
        IReadOnlyList<ViewArchiveFile> files,
        DataSetSeedOptions options,
        CancellationToken cancellationToken)
    {
        var keys = files.Where(file => file.AnnotationKey is not null).Select(file => file.AnnotationKey!).ToList();

        if (keys.Count == 0)
        {
            return 0;
        }

        var completed = await _bulkWriter.CompleteRelationsAsync(
            target.Organization,
            target.Project,
            target.View,
            keys,
            new AnnotationBulkOptions { DryRun = options.DryRun },
            cancellationToken);

        if (completed > 0)
        {
            _logger.LogInformation("Completed the relation arrays of {Count} annotations in {Target}.", completed, target);
        }

        return completed;
    }

    // The lines of one round (indexes in line order) through the bulk writer. One on or below an annotation that
    // failed (in a file or a line) is DependencyFailed without being sent, as the importer does. The failures join the
    // overlay for what comes after them; in a dry run so do the keys the writer would create, and the writer is given
    // the keys the dry run made active so far, which nothing stored.
    private async Task WriteLinesAsync(
        DataSetTarget target,
        IReadOnlyList<DataSetAnnotationLine> annotations,
        ViewImportResult?[] results,
        IReadOnlyList<int> round,
        DataSetSeedOptions options,
        ViewImportOverlay overlay,
        BulkTotals totals,
        CancellationToken cancellationToken)
    {
        // ancestors first, so a key below a DependencyFailed one is DependencyFailed too
        var sent = new List<int>();

        foreach (var index in round.OrderBy(index => annotations[index].Key!.GetDepth()))
        {
            var key = annotations[index].Key!;
            var failed = key.GetAllAncestorKeys()
                .Append(key)
                .Select(candidate => candidate.ToString())
                .Where(overlay.FailedAnnotations.Contains)
                .ToList();

            if (failed.Count > 0)
            {
                results[index] = DependencyFailed(key, failed);
                overlay.AddFailedAnnotation(key);
                continue;
            }

            sent.Add(index);
        }

        if (sent.Count == 0)
        {
            return;
        }

        sent.Sort();
        var progress = totals.Committed > 0 && options.AnnotationProgress is not null
            ? new OffsetProgress(options.AnnotationProgress, totals.Committed)
            : options.AnnotationProgress;
        var bulk = await _bulkWriter.CreateMissingAnnotationsAsync(
            target.Organization,
            target.Project,
            target.View,
            sent.Select(index => annotations[index].Annotation!).ToList(),
            AuditActor.System,
            new AnnotationBulkOptions
            {
                DryRun = options.DryRun,
                Progress = progress,
                DryRunActiveKeys = options.DryRun ? overlay.ActiveAnnotations : null,
            },
            cancellationToken);

        for (var position = 0; position < sent.Count; position++)
        {
            var index = sent[position];
            var result = bulk.Items[position].Result;
            results[index] = result;

            if (IsFailedAnnotation(result))
            {
                overlay.AddFailedAnnotation(annotations[index].Key!);
            }
            else if (options.DryRun && result.Outcome == ViewImportOutcome.Created)
            {
                overlay.AddActiveAnnotation(annotations[index].Key!);
            }
        }

        if (options.DryRun)
        {
            foreach (var ancestor in bulk.AncestorsCreated)
            {
                overlay.AddActiveAnnotation(AnnotationKey.Parse(ancestor));
            }
        }
        else
        {
            totals.Committed += bulk.Items.Count(item => item.Result.Outcome == ViewImportOutcome.Created) + bulk.AncestorsCreated.Count;
        }

        totals.AncestorsCreated.AddRange(bulk.AncestorsCreated);
        totals.RelationUpdates += bulk.RelationUpdates;
    }

    // What the sets of a dry run would have written, which the dry run does not store: what the view would hold, and the
    // project settings once a set would create them.
    private sealed class DryRunWrites
    {
        public ViewImportOverlay View { get; } = new();

        public ProjectSettings? ProjectSettings { get; set; }
    }

    // What the bulk writer reported over the rounds of one set, and what it committed, for the progress.
    private sealed class BulkTotals
    {
        public List<string> AncestorsCreated { get; } = [];

        public int RelationUpdates { get; set; }

        public int Committed { get; set; }
    }

    // The progress of a later round of the bulk writer, counted on from what the earlier rounds committed.
    private sealed class OffsetProgress(IProgress<int> progress, int offset) : IProgress<int>
    {
        public void Report(int value)
        {
            progress.Report(offset + value);
        }
    }
}

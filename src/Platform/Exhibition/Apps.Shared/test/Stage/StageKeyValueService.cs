using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Binding;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.KeyValues;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;

// The pairs of the stage for the platform's key/value binding sources. The lookup follows the rules of
// CosmosKeyValueService.LookupWithMarkerAsync: keys are unique whatever their case, a pair of another view does not
// exist, and a secret is not given without the right to read secrets, which no reader of the stage has.
internal sealed class StageKeyValueService : IKeyValueService
{
    private readonly Dictionary<string, StageKeyValue> _pairs = new(StringComparer.Ordinal);
    private readonly string _organization;
    private readonly string _project;
    private readonly string _view;

    public StageKeyValueService(string organization, string project, string view)
    {
        _organization = organization;
        _project = project;
        _view = view;
    }

    public IReadOnlyList<string> Keys => _pairs.Values.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToList();

    public void Add(KeyValueDocumentItem item)
    {
        var key = KeyValueRules.EnsureKey(item.Key);
        _pairs.Add(KeyValueRules.Normalize(key), new StageKeyValue(key, item.Protection, item.Value, item.ContentType, 1));
    }

    public StageKeyValue? Find(string key)
    {
        return _pairs.GetValueOrDefault(KeyValueRules.Normalize(key));
    }

    // As a write of the API: a pair whose value and content type are the stored ones is left alone. The level stays,
    // and a secret is refused, because the machines of the exhibition have no right to write one.
    public bool Set(string key, string value, string? contentType)
    {
        var pair = Find(KeyValueRules.EnsureKey(key))
            ?? throw KeyValueErrors.NotFound(_view, key);

        if (pair.Protection.IsSecret())
        {
            throw KeyValueErrors.SecretRightsRequired(pair.Key);
        }

        KeyValueRules.EnsureValue(value, pair.Protection);
        KeyValueRules.EnsureContentType(contentType);

        if (string.Equals(pair.Value, value, StringComparison.Ordinal)
            && string.Equals(pair.ContentType, contentType, StringComparison.Ordinal))
        {
            return false;
        }

        _pairs[KeyValueRules.Normalize(pair.Key)] = pair with { Value = value, ContentType = contentType, Version = pair.Version + 1 };
        return true;
    }

    public async Task<KeyValueLookup?> LookupAsync(string organization, string project, string view, string key, bool includeSecrets)
    {
        return (await LookupWithMarkerAsync(organization, project, view, key, includeSecrets)).Value;
    }

    public Task<MarkedRead<KeyValueLookup>> LookupWithMarkerAsync(string organization, string project, string view, string key, bool includeSecrets)
    {
        var pair = IsStage(organization, project, view) && KeyValueRules.IsValidKey(key) ? Find(key) : null;

        if (pair is null)
        {
            return Task.FromResult(new MarkedRead<KeyValueLookup>(null, BindingDependency.Absent));
        }

        var marker = $"\"{pair.Version}\"";
        var lookup = pair.Value is null || (pair.Protection.IsSecret() && !includeSecrets)
            ? null
            : new KeyValueLookup(pair.Key, pair.Protection, pair.Value, pair.ContentType);

        return Task.FromResult(new MarkedRead<KeyValueLookup>(lookup, marker));
    }

    public Task<KeyValuesResponse> ListAsync(string organization, string project, string view, KeyValueListRequest request) => throw NotOnStage();

    public Task<KeyValue?> GetAsync(string organization, string project, string view, string key, KeyValueReadOptions options, KeyValueCaller caller) => throw NotOnStage();

    public Task<KeyValue> SetAsync(string organization, string project, string view, string key, KeyValueWrite write, KeyValueCaller caller) => throw NotOnStage();

    public Task<bool> DeleteAsync(string organization, string project, string view, string key, KeyValueDeleteOptions options, KeyValueCaller caller) => throw NotOnStage();

    public Task<KeyValueBulkResult> RestoreAsync(string organization, string project, string view, KeyValueBulkRequest request, KeyValueCaller caller) => throw NotOnStage();

    public Task<KeyValueBulkResult> PurgeAsync(string organization, string project, string view, KeyValueBulkRequest request, KeyValueCaller caller) => throw NotOnStage();

    public Task<KeyValueBulkResult> ProtectAsync(string organization, string project, string view, KeyValueBulkRequest request, KeyValueCaller caller) => throw NotOnStage();

    public Task<IReadOnlyList<KeyValueVersion>> GetVersionsAsync(string organization, string project, string view, string key) => throw NotOnStage();

    public Task<KeyValue?> GetVersionAsync(string organization, string project, string view, string key, ulong version, bool reveal, KeyValueCaller caller) => throw NotOnStage();

    public Task<DiffResult> GetVersionChangesAsync(string organization, string project, string view, string key, ulong fromVersion, ulong toVersion, KeyValueCaller caller) => throw NotOnStage();

    public Task<KeyValueDocument> ExportAsync(string organization, string project, string view, KeyValueExportRequest request, KeyValueCaller caller) => throw NotOnStage();

    public Task<KeyValueImportResult> ImportAsync(string organization, string project, string view, KeyValueDocument document, KeyValueImportOptions options, KeyValueCaller caller) => throw NotOnStage();

    private static NotSupportedException NotOnStage()
    {
        return new NotSupportedException("The stage holds the pairs for the bindings only.");
    }

    private bool IsStage(string organization, string project, string view)
    {
        return string.Equals(organization, _organization, StringComparison.Ordinal)
               && string.Equals(project, _project, StringComparison.Ordinal)
               && string.Equals(view, _view, StringComparison.Ordinal);
    }
}

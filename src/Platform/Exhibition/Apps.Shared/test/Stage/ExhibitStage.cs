using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Binding;
using _42.Platform.Storyteller.Binding.Language;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.Transferring;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using JsonSerializer = System.Text.Json.JsonSerializer;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;

// The stage of the exhibition in memory: the data set "exhibit" as a seed stores it, read and written as the platform
// reads and writes it, without a database.
//
// The platform's own code: the reader of the set's files, the annotation model and its merge patch with the test of
// a change, the JSON merge and the JSON Patch of the Cosmos DB backend, the order of the direct ancestors, and the
// whole resolve (the bindings as the API registers them, with JSON-e and JSON Logic).
//
// Written again here, because it lives inside the Cosmos DB service: the walk of the calculation (the documents of the
// direct ancestors, then the template of the type, then the own document; see Compose), the versions, and the two
// services the bindings read from. The stage has no schemas, so it accepts a write that a schema of the set refuses.
public sealed class ExhibitStage
{
    // The view the applications read and the Director writes.
    public const string DefaultView = "stage";

    // The folder of the set's files below the output folder of a test project.
    public const string DataSetFolderName = "exhibit";

    // The clock of the committed fixtures.
    public static readonly DateTimeOffset BaselineNow = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private const string BindingProperty = "$binding";
    private const string DefinitionProperty = "$definition";
    private const string ContextProperty = "$context";
    private const string JsonEKind = "jsone";
    private const string NowName = "now";

    // The arrays of the children's names, which the platform keeps and the stage does not.
    private static readonly string[] RelationArrays = ["ContextNames", "ResponsibilityNames", "UnitNames"];

    // How the API writes an annotation: member names as they are, enums by name, nulls left out.
    private static readonly JsonSerializerOptions ApiOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Dictionary<string, StoredConfiguration> _configurations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JObject> _templates = new(StringComparer.Ordinal);
    private readonly StageAnnotationService _annotations;
    private readonly StageKeyValueService _keyValues;
    private readonly IConfigurationBindingResolver _resolver;

    private ExhibitStage(string organization, string project, string view)
    {
        Organization = organization;
        Project = project;
        View = view;
        _annotations = new StageAnnotationService(organization, project, view);
        _keyValues = new StageKeyValueService(organization, project, view);
        _resolver = CreateResolver(_annotations, _keyValues);
    }

    public string Organization { get; }

    public string Project { get; }

    public string View { get; }

    public IReadOnlyList<string> AnnotationKeys => _annotations.Keys;

    public IReadOnlyList<string> KeyValueKeys => _keyValues.Keys;

    // The set from the folder, by default the one a test project links into its output. The organization and the
    // project are the set's own.
    public static ExhibitStage Load(IFileSystem fileSystem, string? folder = null, string view = DefaultView)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var files = ExhibitStageFiles.Read(fileSystem, folder ?? fileSystem.Path.Combine(AppContext.BaseDirectory, DataSetFolderName));
        var stage = new ExhibitStage(files.Organization, files.Project, view);

        foreach (var file in files.Documents)
        {
            stage.Add(file);
        }

        foreach (var item in files.KeyValues)
        {
            stage._keyValues.Add(item);
        }

        stage.EnsureComplete();
        return stage;
    }

    // The annotation as GET annotations/{key} answers it, without the stamps and the arrays of its children's names.
    public JObject GetAnnotation(string key)
    {
        var annotation = _annotations.Get(key);
        var document = ParseAsWritten(JsonSerializer.Serialize(annotation, annotation.GetType(), ApiOptions));

        foreach (var name in RelationArrays)
        {
            document.Remove(name);
        }

        return document;
    }

    public AnnotationStatus GetStatus(string key, DateTimeOffset now)
    {
        return _annotations.Get(key).GetStatus(now);
    }

    // The document written at the annotation, a copy.
    public JObject GetOwnConfiguration(string key)
    {
        return (JObject)GetStored(key).Content.DeepClone();
    }

    // The effective document: ancestors, templates and the own document merged, bindings as they are stored.
    public JObject GetEffectiveConfiguration(string key)
    {
        return Compose(GetKey(key));
    }

    // The Content of GET configuration/{key}/resolved for a reader without the right to read secrets, at the time
    // 'now': the only clock a resolve reads is the one of JSON-e.
    public async Task<JObject> ResolveAsync(string key, DateTimeOffset now)
    {
        var annotationKey = GetKey(key);
        var content = Compose(annotationKey);

        // as CosmosConfigurationService.ResolveConfigurationAsync: @config reads the document as it was before the pass
        var scope = new BindingScope
        {
            Document = content.DeepClone(),
            Context = new ConfigurationBindingContext(FullKey.Create(annotationKey, Organization, Project, View)),
        };

        PinClock(content, now.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        await _resolver.ResolveAsync(content, includeSecrets: false, scope);
        return content;
    }

    public StageKeyValue? GetKeyValue(string key)
    {
        return _keyValues.Find(key);
    }

    // The version of the annotation's own document: 1 after the seed, one more with every write that changes it, and
    // 0 for an annotation without a document.
    public int GetVersion(string key)
    {
        GetKey(key);
        return _configurations.TryGetValue(key, out var stored) ? stored.Version : 0;
    }

    // Stands for the ETag of the annotation: 1 after the seed, one more with every patch that changes it.
    public int GetAnnotationRevision(string key)
    {
        return _annotations.GetRevision(key);
    }

    public int GetKeyValueVersion(string key)
    {
        return (_keyValues.Find(key) ?? throw KeyValueErrors.NotFound(View, key)).Version;
    }

    // PATCH configuration/{key}: an RFC 6902 patch over the own document. False when nothing changed, and then
    // there is no new version. An operation that cannot be applied, as a replace of a missing path, throws
    // JsonPatchException.
    public bool PatchConfiguration(string key, JArray patch)
    {
        ArgumentNullException.ThrowIfNull(patch);

        var stored = GetStored(key);

        // the platform's patch is asynchronous, though it works on memory streams only; it runs on the pool, so a
        // caller that blocks a synchronization context cannot hold it up
        var patched = Task.Run(() => stored.Content.ApplyPatch(patch)).GetAwaiter().GetResult();

        if (JToken.DeepEquals(stored.Content, patched))
        {
            return false;
        }

        _configurations[key] = new StoredConfiguration(patched, stored.Version + 1);
        return true;
    }

    // PATCH annotations/{key}: an RFC 7396 merge patch of the editable members. Values merge name by name, and a null
    // unsets a member. False when nothing changed.
    public bool PatchAnnotation(string key, JObject mergePatch)
    {
        ArgumentNullException.ThrowIfNull(mergePatch);

        var document = JsonNode.Parse(mergePatch.ToString(Formatting.None)) as JsonObject
            ?? throw new ArgumentException("A merge patch is a JSON object.", nameof(mergePatch));

        return _annotations.Patch(key, AnnotationPatch.Merge(document));
    }

    // PUT key-values/{key} of a public pair with the content type it has. False when nothing changed.
    public bool SetKeyValue(string key, string value)
    {
        return _keyValues.Set(key, value, _keyValues.Find(key)?.ContentType);
    }

    // The same with a content type, which is part of the pair: another one is a change, as in the platform.
    public bool SetKeyValue(string key, string value, string? contentType)
    {
        return _keyValues.Set(key, value, contentType);
    }

    // The registrations of the API's Program with the services of the stage. The API adds the Key Vault sources of its
    // deployment, which the set does not use.
    private static IConfigurationBindingResolver CreateResolver(IAnnotationService annotations, IKeyValueService keyValues)
    {
        var services = new ServiceCollection();
        services.AddSingleton(annotations);
        services.AddSingleton(keyValues);
        services.AddSingleton<ConfigBindingFunction>();
        services.AddSingleton(provider =>
            new AnnotationBindingFunction(new Lazy<IAnnotationService>(() => provider.GetRequiredService<IAnnotationService>())));
        services
            .AddConfigurationBindings(options => options
                .AddFunction<ConfigBindingFunction>("config")
                .AddFunction<AnnotationBindingFunction>("annotation"))
            .AddKeyValueBindings();

        return services.BuildServiceProvider().GetRequiredService<IConfigurationBindingResolver>();
    }

    // The vendored JSON-e engine reads the clock of the machine and takes no TimeProvider. A value named 'now' in the
    // context of an envelope wins over that clock, so every JSON-e envelope of the document gets one. An envelope that
    // another envelope's result holds, or one whose $context is a binding itself, keeps the clock of the machine.
    private static void PinClock(JToken token, string now)
    {
        switch (token)
        {
            case JObject envelope when IsJsonEEnvelope(envelope):
            {
                if (envelope.Property(ContextProperty) is null)
                {
                    envelope[ContextProperty] = new JObject();
                }

                if (envelope[ContextProperty] is JObject context)
                {
                    foreach (var property in context.Properties())
                    {
                        PinClock(property.Value, now);
                    }

                    if (context.Property(NowName) is null)
                    {
                        context[NowName] = now;
                    }
                }

                break;
            }

            case JObject document:
            {
                foreach (var property in document.Properties())
                {
                    PinClock(property.Value, now);
                }

                break;
            }

            case JArray array:
            {
                foreach (var item in array)
                {
                    PinClock(item, now);
                }

                break;
            }
        }
    }

    private static bool IsJsonEEnvelope(JObject document)
    {
        return document.Property(BindingProperty)?.Value is JValue { Type: JTokenType.String } kind
               && string.Equals(kind.Value<string>(), JsonEKind, StringComparison.Ordinal)
               && document.Property(DefinitionProperty) is not null;
    }

    // Dates stay the strings the API wrote.
    private static JObject ParseAsWritten(string json)
    {
        using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    private void Add(ViewArchiveFile file)
    {
        var content = file.Content!;

        switch (file.Kind)
        {
            case ViewDocumentKind.Annotation:
            {
                var key = FullKey.Create(file.AnnotationKey!, Organization, Project, View);

                if (!ViewAnnotationDocument.TryRead(content, key, out var annotation, out var errorCode, out var message))
                {
                    throw new InvalidDataException($"The file '{file.Path}' of the data set is not an annotation ({errorCode}): {message}");
                }

                _annotations.Add(annotation);
                break;
            }

            case ViewDocumentKind.Configuration:
            {
                // a write applies $remove and $patch before it stores the document; the set has neither
                if (content.Property("$remove") is not null || content.Property("$patch") is not null)
                {
                    throw new NotSupportedException($"The file '{file.Path}' has a $remove or a $patch, which the stage does not apply.");
                }

                _configurations.Add(file.AnnotationKey!.ToString(), new StoredConfiguration(content, 1));
                break;
            }

            case ViewDocumentKind.Template:
                _templates.Add(file.AnnotationType!, content);
                break;

            default:
                // the schemas, which the stage does not check
                break;
        }
    }

    // A seed creates a missing ancestor; the stage wants the set to hold every annotation it builds on.
    private void EnsureComplete()
    {
        var keys = _annotations.Keys.ToHashSet(StringComparer.Ordinal);
        var needed = _configurations.Keys
            .Concat(keys.SelectMany(key => AnnotationKey.Parse(key).GetAllAncestorKeys().Select(ancestor => ancestor.ToString())));
        var missing = needed.Where(key => !keys.Contains(key)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        if (missing.Count > 0)
        {
            throw new InvalidDataException($"The data set has no annotation {string.Join(", ", missing)}.");
        }
    }

    // One calculation of CosmosConfigurationService.CalculateConfigurationAsync: the finished document of each direct
    // ancestor in the platform's merge order, then the template of the type, then the own document. A shared ancestor
    // (the Company of an AppUsage, the Solution of a JobInstance) is so merged once per branch, as in the platform.
    private JObject Compose(AnnotationKey key)
    {
        var document = new JObject();

        foreach (var ancestor in key.GetDirectAncestorKeys())
        {
            document.MergeInto(Compose(ancestor));
        }

        if (_templates.TryGetValue(key.TypeCode.ToLowerInvariant(), out var template))
        {
            document.MergeInto((JObject)template.DeepClone());
        }

        if (_configurations.TryGetValue(key.ToString(), out var stored))
        {
            document.MergeInto((JObject)stored.Content.DeepClone());
        }

        return document;
    }

    private AnnotationKey GetKey(string key)
    {
        _annotations.Get(key);
        return AnnotationKey.Parse(key);
    }

    private StoredConfiguration GetStored(string key)
    {
        GetKey(key);
        return _configurations.TryGetValue(key, out var stored) ? stored : throw new ConfigurationNotFoundException(key);
    }

    private sealed record class StoredConfiguration(JObject Content, int Version);
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using _42.Monorepo.Cli.Configuration;
using Microsoft.Extensions.Configuration;

namespace _42.Monorepo.Cli.Triggers.Configuration;

/// <summary>
/// Reads the triggers, events and dependencies of <c>mrepo.json</c>. It walks through the JSON instead of binding it, because the
/// binder of <c>Microsoft.Extensions.Configuration</c> drops <c>"verify": false</c>, <c>"push": {}</c> and every misspelled name
/// without an error, and a trigger that is dropped is a build that silently never runs.
/// </summary>
internal sealed partial class TriggersConfigurationReader
{
    public const int MINIMUM_STAGE = 1;
    public const int MAXIMUM_STAGE = 3;

    private static readonly string[] DefaultShared = ["global.json", "nuget.config", Constants.MONOREPO_CONFIG_JSON];

    private static readonly string[] DefaultInherited =
    [
        ".editorconfig",
        ".globalconfig",
        "Directory.Build.props",
        "Directory.Build.targets",
        Constants.PACKAGES_FILE_NAME,
        "stylecop.json",
        Constants.VERSION_FILE_NAME,
    ];

    // What the triggers read of an item, besides its path.
    private static readonly string[] UsedItemMembers = [ConfigurationSections.EVENTS, "dependencies", "scripts", "type"];

    private readonly List<string> _errors = [];

    private TriggersConfigurationReader()
    {
        // no operation
    }

    [GeneratedRegex(@"\A[a-z][a-z0-9-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex EventNameRegex { get; }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex RunnerRegex { get; }

    // As ConventionalParser reads the type of a commit.
    [GeneratedRegex(@"\A:?\w+:?\z", RegexOptions.CultureInvariant)]
    private static partial Regex CommitTypeRegex { get; }

    [GeneratedRegex(@"\A(?!GITHUB_|MREPO_)[A-Z_][A-Z0-9_]*\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SecretNameRegex { get; }

    /// <exception cref="TriggerException">The configuration is not valid; the messages name every problem and its place.</exception>
    public static TriggersConfiguration Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var reader = new TriggersConfigurationReader();
            var configuration = reader.ReadRoot(document.RootElement);

            if (reader._errors.Count > 0)
            {
                throw new TriggerException(reader._errors.Select(error => $"{Constants.MONOREPO_CONFIG_JSON}: {error}").ToList());
            }

            EnsureLoadable(json);
            return configuration;
        }
        catch (FormatException exception)
        {
            throw new TriggerException($"{Constants.MONOREPO_CONFIG_JSON} cannot be loaded: {exception.Message}");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // The second one is for half of a character, such as '\ud800', which is found only when its text is read.
            throw new TriggerException($"{Constants.MONOREPO_CONFIG_JSON} is no valid JSON: {exception.Message}");
        }
    }

    // The tool loads the whole file before a command runs, and refuses a name that is defined twice in any part of it, also in one that
    // nothing here reads. A commit with such a file started nothing.
    private static void EnsureLoadable(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        new ConfigurationBuilder().AddJsonStream(stream).Build();
    }

    private static string Describe(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Object => "an object",
            JsonValueKind.Array => "an array",
            JsonValueKind.String => $"'{element.GetString()}'",
            _ => element.GetRawText(),
        };
    }

    /// <summary>
    /// Finds a member of an object, and reports it when it is defined twice: the binder puts both together, so without an error
    /// the plan would know only a part of what the tool runs.
    /// </summary>
    private bool TryGet(JsonElement owner, string? ownerPath, string name, out JsonElement value)
    {
        var isFound = false;
        value = default;

        if (owner.ValueKind is not JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in owner.EnumerateObject().Where(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            if (isFound)
            {
                ReportDuplicate(ownerPath is null ? property.Name : $"{ownerPath}.{property.Name}");
                continue;
            }

            isFound = true;
            value = property.Value;
        }

        return isFound;
    }

    private void ReportDuplicate(string path)
    {
        _errors.Add($"{path}: is defined twice (the case of the letters makes no difference)");
    }

    // The binder makes no difference between null and nothing, but a text of a number or false.
    private string? ReadOptionalText(JsonElement owner, string ownerPath, string name)
    {
        if (!TryGet(owner, ownerPath, name, out var value) || value.ValueKind is JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind is JsonValueKind.String)
        {
            return value.GetString();
        }

        _errors.Add($"{ownerPath}.{name}: expected a text, found {Describe(value)}");
        return null;
    }

    private Dictionary<string, string> ReadScripts(JsonElement owner, string ownerPath, StringComparer comparer)
    {
        var scripts = new Dictionary<string, string>(comparer);

        if (!TryGet(owner, ownerPath, "scripts", out var xScripts) || xScripts.ValueKind is JsonValueKind.Null)
        {
            return scripts;
        }

        if (xScripts.ValueKind is not JsonValueKind.Object)
        {
            _errors.Add($"{ownerPath}.scripts: expected an object, found {Describe(xScripts)}");
            return scripts;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var script in xScripts.EnumerateObject())
        {
            if (!names.Add(script.Name))
            {
                ReportDuplicate($"{ownerPath}.scripts.{script.Name}");
                continue;
            }

            switch (script.Value.ValueKind)
            {
                case JsonValueKind.String:
                    scripts[script.Name] = script.Value.GetString()!;
                    break;

                // The binder makes a script without a text of them, and that hides the one from above.
                case JsonValueKind.Null:
                case JsonValueKind.Array when script.Value.GetArrayLength() < 1:
                case JsonValueKind.Object when script.Value.GetPropertyCount() < 1:
                    scripts[script.Name] = string.Empty;
                    break;

                // The one from above would run instead, or a text such as 'False'.
                default:
                    _errors.Add($"{ownerPath}.scripts.{script.Name}: expected a text, found {Describe(script.Value)}");
                    break;
            }
        }

        return scripts;
    }

    private TriggersConfiguration ReadRoot(JsonElement root)
    {
        if (root.ValueKind is not JsonValueKind.Object)
        {
            _errors.Add($"expected an object, found {Describe(root)}");
            return new TriggersConfiguration { Shared = [], Inherited = [], Ignored = [] };
        }

        var triggers = TryGet(root, null, ConfigurationSections.TRIGGERS, out var xTriggers)
            ? ReadMembers(xTriggers, ConfigurationSections.TRIGGERS, "shared", "inherited", "ignore", ConfigurationSections.EVENTS)
            : [];

        var events = ReadEventDefinitions(triggers);
        TryGet(root, null, ConfigurationSections.REPO, out var xRepository);

        return new TriggersConfiguration
        {
            Shared = ReadPatterns(triggers, "shared") ?? CreatePatterns(DefaultShared),
            Inherited = ReadInherited(triggers) ?? CreatePatterns(DefaultInherited),
            Ignored = ReadPatterns(triggers, "ignore") ?? [],
            Events = events,
            Items = ReadItems(root, events),
            Types = ReadTypes(root, events),
            RepositoryScripts = ReadScripts(xRepository, ConfigurationSections.REPO, StringComparer.OrdinalIgnoreCase),
            Shell = ReadOptionalText(xRepository, ConfigurationSections.REPO, "shell"),
        };
    }

    private Dictionary<string, EventDefinition> ReadEventDefinitions(Dictionary<string, Member> triggers)
    {
        var events = new Dictionary<string, EventDefinition>(StringComparer.Ordinal);

        if (!triggers.TryGetValue(ConfigurationSections.EVENTS, out var section))
        {
            return events;
        }

        foreach (var (name, member) in ReadMembers(section.Value, section.Path))
        {
            if (!EventNameRegex.IsMatch(name))
            {
                _errors.Add($"{member.Path}: the name of an event has only lower case letters, digits and dashes, and starts with a letter");
            }

            var members = ReadMembers(member.Value, member.Path, "stage", "on");
            var conditions = ReadConditions(members) ?? [];
            var stage = 0;

            if (member.Value.ValueKind is JsonValueKind.Object)
            {
                if (!members.TryGetValue("stage", out var xStage))
                {
                    _errors.Add($"{member.Path}.stage: is missing; it is a number from {MINIMUM_STAGE} to {MAXIMUM_STAGE}");
                }
                else if (xStage.Value.ValueKind is not JsonValueKind.Number
                    || !xStage.Value.TryGetInt32(out stage)
                    || stage is < MINIMUM_STAGE or > MAXIMUM_STAGE)
                {
                    _errors.Add($"{xStage.Path}: expected a number from {MINIMUM_STAGE} to {MAXIMUM_STAGE}, found {Describe(xStage.Value)}");
                }

                if (!members.ContainsKey("on"))
                {
                    _errors.Add($"{member.Path}.on: is missing; it says when the event starts");
                }
            }

            // Also with errors: it is defined, so the items that use it are no additional errors.
            events[name] = new EventDefinition(name, stage, conditions);
        }

        return events;
    }

    private Dictionary<string, ItemConfiguration> ReadItems(JsonElement root, Dictionary<string, EventDefinition> events)
    {
        var items = new Dictionary<string, ItemConfiguration>(StringComparer.Ordinal);

        if (!TryGet(root, null, ConfigurationSections.ITEMS, out var xItems) || xItems.ValueKind is JsonValueKind.Null)
        {
            return items;
        }

        // Without this, all of their events would be gone and nobody would see it.
        if (xItems.ValueKind is not JsonValueKind.Array)
        {
            _errors.Add($"{ConfigurationSections.ITEMS}: expected an array, found {Describe(xItems)}");
            return items;
        }

        foreach (var (index, xItem) in xItems.EnumerateArray().Index())
        {
            var indexPath = $"{ConfigurationSections.ITEMS}[{index}]";

            if (!TryGet(xItem, indexPath, "path", out var xPath)
                || xPath.ValueKind is not JsonValueKind.String
                || string.IsNullOrWhiteSpace(xPath.GetString()))
            {
                if (UsedItemMembers.Any(name => TryGet(xItem, indexPath, name, out _)))
                {
                    _errors.Add($"{indexPath}.path: is missing");
                }

                continue;
            }

            var path = RepositoryPath.Normalize(xPath.GetString()!);
            var jsonPath = $"{ConfigurationSections.ITEMS}['{path}']";

            var item = new ItemConfiguration(path, jsonPath)
            {
                Type = ReadOptionalText(xItem, jsonPath, "type"),
                Dependencies = TryGet(xItem, jsonPath, "dependencies", out var xDependencies)
                    ? ReadTexts(new Member(xDependencies, $"{jsonPath}.dependencies"))
                    : [],
                Scripts = ReadScripts(xItem, jsonPath, StringComparer.OrdinalIgnoreCase),
                Events = ReadEventDeclarations(xItem, jsonPath, events, canBeOff: true),
            };

            if (!items.TryAdd(path, item))
            {
                _errors.Add($"{jsonPath}: is defined twice");
            }
        }

        return items;
    }

    private Dictionary<string, TypeConfiguration> ReadTypes(JsonElement root, Dictionary<string, EventDefinition> events)
    {
        var types = new Dictionary<string, TypeConfiguration>(StringComparer.Ordinal);

        if (!TryGet(root, null, ConfigurationSections.TYPES, out var xTypes) || xTypes.ValueKind is JsonValueKind.Null)
        {
            return types;
        }

        foreach (var (name, member) in ReadMembers(xTypes, ConfigurationSections.TYPES))
        {
            types[name] = new TypeConfiguration(name, member.Path)
            {
                // With their case, as DictionaryExtensions.MergeLeft and so ScriptingService.FindScript look them up.
                Scripts = ReadScripts(member.Value, member.Path, StringComparer.Ordinal),
                Events = ReadEventDeclarations(member.Value, member.Path, events, canBeOff: false),
            };
        }

        return types;
    }

    private Dictionary<string, EventDeclaration> ReadEventDeclarations(
        JsonElement owner,
        string ownerPath,
        Dictionary<string, EventDefinition> events,
        bool canBeOff)
    {
        var declarations = new Dictionary<string, EventDeclaration>(StringComparer.Ordinal);

        if (!TryGet(owner, ownerPath, ConfigurationSections.EVENTS, out var section))
        {
            return declarations;
        }

        foreach (var (name, member) in ReadMembers(section, $"{ownerPath}.{ConfigurationSections.EVENTS}"))
        {
            if (!events.ContainsKey(name))
            {
                _errors.Add($"{member.Path}: there is no event '{name}' in {ConfigurationSections.TRIGGERS}.{ConfigurationSections.EVENTS}");
            }

            if (member.Value.ValueKind is JsonValueKind.False && canBeOff)
            {
                declarations[name] = new EventDeclaration(name, member.Path) { IsOff = true };
                continue;
            }

            if (member.Value.ValueKind is not JsonValueKind.Object)
            {
                _errors.Add($"{member.Path}: expected an object{(canBeOff ? " or false" : string.Empty)}, found {Describe(member.Value)}");
                continue;
            }

            declarations[name] = ReadEventDeclaration(name, member);
        }

        return declarations;
    }

    private EventDeclaration ReadEventDeclaration(string name, Member declaration)
    {
        var members = ReadMembers(declaration.Value, declaration.Path, "script", "on", "environment", "secrets", "runner", "requires");
        var script = ReadText(members, "script") ?? name;
        var environment = ReadText(members, "environment");
        var runner = ReadText(members, "runner");
        var secrets = members.TryGetValue("secrets", out var xSecrets) ? ReadTexts(xSecrets) : [];
        var requires = members.TryGetValue("requires", out var xRequires) ? ReadTexts(xRequires) : null;

        if (script.Contains(':', StringComparison.Ordinal))
        {
            _errors.Add($"{declaration.Path}.script: the name '{script}' cannot have a ':', which separates the keys of the configuration");
        }

        if (runner is not null && !RunnerRegex.IsMatch(runner))
        {
            _errors.Add($"{declaration.Path}.runner: '{runner}' is no label of a runner");
        }

        foreach (var secret in secrets.Where(secret => !SecretNameRegex.IsMatch(secret)))
        {
            _errors.Add($"{declaration.Path}.secrets: '{secret}' is no name of a secret (letters, digits and '_', and it cannot start with GITHUB_ or MREPO_)");
        }

        if (secrets.Count > 0 && environment is null)
        {
            _errors.Add($"{declaration.Path}.secrets: needs an environment; the environment is what protects the secrets");
        }

        foreach (var tool in (requires ?? []).Where(tool => tool is not (EventDeclaration.DOTNET or EventDeclaration.NODE)))
        {
            _errors.Add($"{declaration.Path}.requires: '{tool}' is unknown; known are {EventDeclaration.DOTNET} and {EventDeclaration.NODE}");
        }

        return new EventDeclaration(name, declaration.Path)
        {
            Script = script,
            Conditions = ReadConditions(members),
            Environment = environment,
            Secrets = secrets,
            Runner = runner ?? EventDeclaration.DEFAULT_RUNNER,
            Requires = requires ?? [EventDeclaration.DOTNET],
        };
    }

    private List<TriggerCondition>? ReadConditions(Dictionary<string, Member> owner)
    {
        if (!owner.TryGetValue("on", out var on))
        {
            return null;
        }

        var conditions = new List<TriggerCondition>();

        if (on.Value.ValueKind is not JsonValueKind.Array || on.Value.GetArrayLength() < 1)
        {
            _errors.Add($"{on.Path}: expected a list of at least one trigger, found {(on.Value.ValueKind is JsonValueKind.Array ? "an empty one" : Describe(on.Value))}");
            return conditions;
        }

        foreach (var (index, xEntry) in on.Value.EnumerateArray().Index())
        {
            var path = $"{on.Path}[{index}]";
            var entry = ReadMembers(xEntry, path, "pullRequest", "push");

            if (xEntry.ValueKind is JsonValueKind.Object && entry.Count != 1)
            {
                _errors.Add($"{path}: expected exactly one of pullRequest and push");
                continue;
            }

            if (entry.TryGetValue("pullRequest", out var pullRequest))
            {
                var filters = ReadMembers(pullRequest.Value, pullRequest.Path, "source", "target", "commitTypes");
                conditions.Add(new TriggerCondition(TriggerKind.PullRequest)
                {
                    Source = ReadFilter(filters, "source"),
                    Target = ReadFilter(filters, "target"),
                    CommitTypes = ReadCommitTypes(filters),
                });
            }

            if (entry.TryGetValue("push", out var push))
            {
                var filters = ReadMembers(push.Value, push.Path, "branches", "commitTypes");
                conditions.Add(new TriggerCondition(TriggerKind.Push)
                {
                    Branches = ReadFilter(filters, "branches"),
                    CommitTypes = ReadCommitTypes(filters),
                });
            }
        }

        return conditions;
    }

    private IReadOnlyList<GlobPattern>? ReadFilter(Dictionary<string, Member> filters, string name)
    {
        var patterns = ReadPatterns(filters, name);

        if (patterns is { Count: < 1 } && filters[name].Value.ValueKind is JsonValueKind.Array)
        {
            ReportEmptyFilter(filters[name]);
        }

        return patterns;
    }

    private List<string>? ReadCommitTypes(Dictionary<string, Member> filters)
    {
        if (!filters.TryGetValue("commitTypes", out var member))
        {
            return null;
        }

        var types = ReadTexts(member);

        if (types.Count < 1 && member.Value.ValueKind is JsonValueKind.Array)
        {
            ReportEmptyFilter(member);
        }

        // Such as 'feat, fix' in one text. It would match nothing, and nobody would see why.
        foreach (var type in types.Where(type => !CommitTypeRegex.IsMatch(type)))
        {
            _errors.Add($"{member.Path}: '{type}' is no type of a commit, which is one word");
        }

        return types;
    }

    private void ReportEmptyFilter(Member member)
    {
        // A filter with an error in one of its entries is not empty.
        if (member.Value.GetArrayLength() < 1)
        {
            _errors.Add($"{member.Path}: an empty list allows nothing; leave it out to allow everything");
        }
    }

    private List<GlobPattern>? ReadInherited(Dictionary<string, Member> triggers)
    {
        var patterns = ReadPatterns(triggers, "inherited");

        foreach (var pattern in (patterns ?? []).Where(pattern => pattern.Text.Contains('/', StringComparison.Ordinal)))
        {
            _errors.Add($"{triggers["inherited"].Path}: '{pattern.Text}' has to be the name of a file, without a folder");
        }

        return patterns;
    }

    private List<GlobPattern>? ReadPatterns(Dictionary<string, Member> owner, string name)
    {
        if (!owner.TryGetValue(name, out var member))
        {
            return null;
        }

        var patterns = new List<GlobPattern>();

        foreach (var text in ReadTexts(member))
        {
            if (!GlobPattern.TryParse(text, out var pattern, out var error))
            {
                _errors.Add($"{member.Path}: {error}");
                continue;
            }

            patterns.Add(pattern);
        }

        return patterns;
    }

    private static List<GlobPattern> CreatePatterns(string[] texts)
    {
        return texts.Select(GlobPattern.Create).ToList();
    }

    private string? ReadText(Dictionary<string, Member> owner, string name)
    {
        if (!owner.TryGetValue(name, out var member))
        {
            return null;
        }

        if (member.Value.ValueKind is JsonValueKind.String && !string.IsNullOrWhiteSpace(member.Value.GetString()))
        {
            return member.Value.GetString();
        }

        _errors.Add($"{member.Path}: expected a text, found {Describe(member.Value)}");
        return null;
    }

    private List<string> ReadTexts(Member member)
    {
        var texts = new List<string>();

        if (member.Value.ValueKind is not JsonValueKind.Array)
        {
            _errors.Add($"{member.Path}: expected a list of texts, found {Describe(member.Value)}");
            return texts;
        }

        foreach (var (index, xText) in member.Value.EnumerateArray().Index())
        {
            if (xText.ValueKind is not JsonValueKind.String || string.IsNullOrWhiteSpace(xText.GetString()))
            {
                _errors.Add($"{member.Path}[{index}]: expected a text, found {Describe(xText)}");
                continue;
            }

            var text = xText.GetString()!;

            // It would match nothing, and nobody would see why.
            if (text.Length != text.Trim().Length)
            {
                _errors.Add($"{member.Path}[{index}]: '{text}' has white space at its start or end");
                continue;
            }

            texts.Add(text);
        }

        return texts;
    }

    /// <summary>
    /// Reads the members of an object, and reports the ones that are unknown (when the known ones are given) or defined twice.
    /// The names are the known ones, or else as they are written.
    /// </summary>
    private Dictionary<string, Member> ReadMembers(JsonElement element, string path, params string[] knownNames)
    {
        var members = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);

        if (element.ValueKind is not JsonValueKind.Object)
        {
            _errors.Add($"{path}: expected an object, found {Describe(element)}");
            return members;
        }

        foreach (var property in element.EnumerateObject())
        {
            var memberPath = $"{path}.{property.Name}";
            var name = property.Name;

            if (knownNames.Length > 0)
            {
                var knownName = knownNames.FirstOrDefault(known => known.Equals(name, StringComparison.OrdinalIgnoreCase));

                if (knownName is null)
                {
                    _errors.Add($"{memberPath}: is unknown; known are {string.Join(", ", knownNames)}");
                    continue;
                }

                name = knownName;
            }

            if (!members.TryAdd(name, new Member(property.Value, memberPath)))
            {
                ReportDuplicate(memberPath);
            }
        }

        return members;
    }

    private readonly record struct Member(JsonElement Value, string Path);
}

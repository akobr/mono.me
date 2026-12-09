using System.IO.Abstractions;
using System.Text.Json;

using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.V1.Models;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.Health;

// The build of the running API, read once and kept for the life of the process. The commit compiled into the assembly
// wins, as it is what the code is; build.json next to the assembly, which the deployment workflow writes into the package,
// only adds when the package was built, and only when it names the same commit. Without a commit in the assembly the
// file's own commit is used. A file that is not valid JSON, has no valid Commit or names another commit is ignored with
// one warning, never with its content.
internal sealed class BuildInfoProvider : IBuildInfoProvider
{
    public const string FileName = "build.json";

    private const int CommitLength = 40;

    private readonly Lazy<BuildInfo?> _build;

    public BuildInfoProvider(IFileSystem fileSystem, ILogger<BuildInfoProvider> logger, IConfiguration configuration)
        : this(fileSystem, logger, configuration, AppContext.BaseDirectory, ThisAssembly.GitCommitId)
    {
    }

    // baseDirectory: the folder of build.json; assemblyCommit: the commit compiled into the assembly, empty without git.
    internal BuildInfoProvider(IFileSystem fileSystem, ILogger logger, IConfiguration configuration, string baseDirectory, string? assemblyCommit)
    {
        // The Sentry release only while errors go to Sentry (a valid Sentry:Dsn), so a deployment can link it.
        var release = configuration.IsErrorReportingEnabled() ? ErrorReportingEntryPoint.GetRelease() : null;
        var path = fileSystem.Path.Combine(baseDirectory, FileName);
        _build = new Lazy<BuildInfo?>(() => Read(fileSystem, logger, path, assemblyCommit, release), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public BuildInfo? Get() => _build.Value;

    // 40 hex characters, in lower case; null for anything else.
    internal static string? NormalizeCommit(string? value)
    {
        var commit = value?.Trim();

        if (commit is null || commit.Length != CommitLength || !commit.All(char.IsAsciiHexDigit))
        {
            return null;
        }

        return commit.ToLowerInvariant();
    }

    private static BuildInfo? Read(IFileSystem fileSystem, ILogger logger, string path, string? assemblyCommit, string? release)
    {
        var commit = NormalizeCommit(assemblyCommit);
        var file = ReadFile(fileSystem, logger, path);
        DateTimeOffset? builtAt = null;

        if (file is not null)
        {
            if (commit is null)
            {
                commit = file.Commit;
                builtAt = file.BuiltAt;
            }
            else if (file.Commit == commit)
            {
                builtAt = file.BuiltAt;
            }
            else
            {
                Ignore(logger, "it names another commit than the assembly");
            }
        }

        return commit is null ? null : new BuildInfo { Commit = commit, BuiltAt = builtAt, Release = release };
    }

    // The commit and the time of build.json; null without the file, or with its warning when it doesn't count.
    private static BuildFile? ReadFile(IFileSystem fileSystem, ILogger logger, string path)
    {
        if (!fileSystem.File.Exists(path))
        {
            return null;
        }

        string? commit;
        DateTimeOffset? builtAt;

        try
        {
            using var document = JsonDocument.Parse(fileSystem.File.ReadAllText(path));
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                Ignore(logger, "it has no valid Commit");
                return null;
            }

            commit = NormalizeCommit(root.TryGetProperty(nameof(BuildFile.Commit), out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null);

            // A BuiltAt that is no ISO 8601 date and time is left out; the commit still counts.
            builtAt = root.TryGetProperty(nameof(BuildFile.BuiltAt), out var time) && time.ValueKind == JsonValueKind.String && time.TryGetDateTimeOffset(out var parsed)
                ? parsed
                : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // A string with a lone surrogate (\uD800) parses, but GetString() throws InvalidOperationException. Either
            // exception's message quotes a piece of the file, so it stays out of the log.
            Ignore(logger, "it is not valid JSON");
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Ignore(logger, "it cannot be read");
            return null;
        }

        if (commit is null)
        {
            Ignore(logger, "it has no valid Commit");
            return null;
        }

        return new BuildFile(commit, builtAt);
    }

    private static void Ignore(ILogger logger, string reason)
    {
        logger.LogWarning("The build.json of the package is ignored: {Reason}.", reason);
    }

    private sealed record BuildFile(string Commit, DateTimeOffset? BuiltAt);
}

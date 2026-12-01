using System.IO.Abstractions;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Configuring;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using NJsonSchema;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// The API of the platform as far as the Director uses it, on Kestrel on a free port of the loopback: the three write
// routes, which write to the stage in memory (the data set "exhibit" with the platform's own merge, patch and binding
// code) and answer with the bodies of the real API, and the key set of the test issuer.
//
// The stage has no schemas, so the one schema that the catalog runs into is checked here: the schema of usg.acme.hr
// from the files of the data set, by the platform's schema engine (NJsonSchema), with the refusal in the body and the
// words of the real API. It allows at most nine lives per employee. A test can add rules that fail, hold or drop
// writes.
internal sealed class FakePlatform : IAsyncDisposable
{
    public const string ApiKey = "2s.ZmFrZQ.the-directors-test-key";

    // The message of the API for a configuration that its schema refuses (SchemaValidationException): one sentence
    // for every violation.
    public const string SchemaMessage = "One or more existing configurations are not compliant with the provided schema.";

    // What the schema engine says to more than nine lives, as the API writes an error: "{path}: {kind}".
    public const string TooManyLives = "#/hr.survivalTracking.livesPerEmployee: NumberTooBig";

    // The one annotation whose schema is checked. No other schema of the set applies to its document (none of the type
    // usg, and none of sbt.acme or rst.hr for their Applications), so its own file is the whole combined schema.
    private const string SchemaKey = "usg.acme.hr";

    private readonly WebApplication _app;
    private readonly JsonSchema _schema;
    private readonly Lock _gate = new();
    private readonly List<FakeWrite> _writes = [];
    private readonly List<Rule> _rules = [];
    private readonly List<TestKey> _keys = [TestKey.First];

    private int _keyReads;

    private FakePlatform(WebApplication app, ExhibitStage stage, JsonSchema schema, FakeTimeProvider? clock)
    {
        _app = app;
        _schema = schema;
        Stage = stage;
        Clock = clock;
    }

    // The stage that the writes go to. Read it only while the Director is not writing.
    public ExhibitStage Stage { get; }

    public FakeTimeProvider? Clock { get; }

    public string Url => _app.Urls.First();

    public string ApiUrl => $"{Url}/api";

    public string JwksUrl => $"{Url}/jwks";

    // How long every write takes on the clock of the test: the fake moves the clock by this much before it answers.
    public TimeSpan WriteTakes { get; set; }

    // False for a view that was seeded without its schemas: ten lives are then stored.
    public bool EnforceSchema { get; set; } = true;

    // The key set answers 503 while this is set.
    public bool KeysDown { get; set; }

    public int KeyReads => Volatile.Read(ref _keyReads);

    public IReadOnlyList<FakeWrite> Writes
    {
        get
        {
            lock (_gate)
            {
                return _writes.ToList();
            }
        }
    }

    public static async Task<FakePlatform> StartAsync(FakeTimeProvider? clock = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        var app = builder.Build();
        var fileSystem = new FileSystem();
        var schemaPath = fileSystem.Path.Combine(AppContext.BaseDirectory, ExhibitStage.DataSetFolderName, "schemas", $"{SchemaKey}.schema.json");
        var schema = await JsonSchema.FromJsonAsync(fileSystem.File.ReadAllText(schemaPath));
        var platform = new FakePlatform(app, ExhibitStage.Load(fileSystem), schema, clock);

        app.MapMethods("/api/v1/{organization}/{project}/{view}/configuration/{key}", [HttpMethods.Patch], platform.WriteAsync);
        app.MapMethods("/api/v1/{organization}/{project}/{view}/annotations/{key}", [HttpMethods.Patch], platform.WriteAsync);
        app.MapPut("/api/v1/{organization}/{project}/{view}/key-values/{key}", platform.WriteAsync);
        app.MapGet("/jwks", platform.GetKeys);

        await app.StartAsync();
        return platform;
    }

    // The first rule that matches a write and has a turn left decides what happens to it.
    public void When(Func<FakeWrite, bool> matches, FakeReaction reaction, int times = int.MaxValue)
    {
        lock (_gate)
        {
            _rules.Add(new Rule(matches, reaction) { Left = times });
        }
    }

    public void ClearRules()
    {
        lock (_gate)
        {
            _rules.Clear();
        }
    }

    public void ClearWrites()
    {
        lock (_gate)
        {
            _writes.Clear();
        }
    }

    // The issuer rotates a key in: the set publishes it from now on.
    public void Publish(TestKey key)
    {
        lock (_gate)
        {
            _keys.Add(key);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private static IResult Error(int status, string message, string? errorCode = null)
    {
        var body = new JObject { ["Message"] = message };

        if (errorCode is not null)
        {
            body["ErrorCode"] = errorCode;
        }

        return Json(status, body);
    }

    private static IResult Json(int status, JToken body)
    {
        return Results.Content(body.ToString(Formatting.None), "application/json; charset=utf-8", statusCode: status);
    }

    // The body as it was sent: a text that looks like a date stays a text.
    private static JToken? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
        return JToken.Load(reader);
    }

    // The 409 of the API for a document that its schema refuses (SchemaValidationErrorResponse), as its serializer
    // writes it: the members of the derived type first, and no member without a value. So there is no ErrorCode.
    private static IResult SchemaConflict(FakeWrite write, IEnumerable<string> errors)
    {
        return Json(StatusCodes.Status409Conflict, new JObject
        {
            ["Errors"] = new JArray(new JObject
            {
                ["AnnotationKey"] = write.Key,
                ["ViewName"] = write.View,
                ["Errors"] = new JArray(errors),
            }),
            ["Message"] = SchemaMessage,
        });
    }

    private IResult GetKeys()
    {
        Interlocked.Increment(ref _keyReads);

        if (KeysDown)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        lock (_gate)
        {
            var keys = new JsonArray([.. _keys.Select(key => key.ToJwk())]);
            return Results.Content(new JsonObject { ["keys"] = keys }.ToJsonString(), "application/json");
        }
    }

    private async Task<IResult> WriteAsync(HttpContext context, string organization, string project, string view, string key)
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = Parse(await reader.ReadToEndAsync(context.RequestAborted));
        var route = context.Request.Path.Value!.Split('/')[^2];
        FakeWrite write;
        FakeReaction? reaction;

        lock (_gate)
        {
            write = new FakeWrite(
                _writes.Count + 1,
                context.Request.Method,
                context.Request.Path.Value!,
                view,
                route,
                key,
                context.Request.ContentType,
                body,
                context.Request.Headers.Authorization.ToString(),
                Clock?.GetUtcNow() ?? DateTimeOffset.UtcNow);

            _writes.Add(write);

            var rule = _rules.FirstOrDefault(candidate => candidate.Left > 0 && candidate.Matches(write));
            reaction = rule?.Reaction;

            if (rule is not null)
            {
                rule.Left--;
            }
        }

        if (reaction?.Gate is { } gate)
        {
            await gate.WaitAsync(context.RequestAborted);
        }

        if (reaction?.Hang == true)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted);
        }

        if (reaction?.Abort == true)
        {
            context.Abort();
            return Results.Empty;
        }

        var answer = Answer(write, reaction, organization, project);

        if (WriteTakes > TimeSpan.Zero)
        {
            Clock?.Advance(WriteTakes);
        }

        return answer;
    }

    private IResult Answer(FakeWrite write, FakeReaction? reaction, string organization, string project)
    {
        // as the API: the machine first, then the target
        if (!string.Equals(write.Authorization, $"ApiKey {ApiKey}", StringComparison.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        if (reaction?.RawBody is { } raw)
        {
            return Results.Content(raw, "text/html", statusCode: reaction.Status ?? StatusCodes.Status502BadGateway);
        }

        if (reaction?.SchemaError is { } schemaError)
        {
            return SchemaConflict(write, [schemaError]);
        }

        if (reaction?.Status is { } status && !reaction.Commit)
        {
            return Error(status, reaction.Message!, reaction.ErrorCode);
        }

        if (!string.Equals(organization, Stage.Organization, StringComparison.Ordinal)
            || !string.Equals(project, Stage.Project, StringComparison.Ordinal)
            || !string.Equals(write.View, Stage.View, StringComparison.Ordinal))
        {
            return Error(StatusCodes.Status404NotFound, $"The view '{write.View}' does not exist.", ErrorCodes.NotFound);
        }

        var stored = Store(write);

        return reaction?.Status is { } failure
            ? Error(failure, reaction.Message!, reaction.ErrorCode)
            : stored;
    }

    // Writes to the stage and answers as the API does: the stored document on a 200, an ErrorResponse otherwise.
    private IResult Store(FakeWrite write)
    {
        lock (_gate)
        {
            try
            {
                switch (write.Route)
                {
                    case FakeWrite.ConfigurationRoute:
                    {
                        if (write.Body is not JArray patch)
                        {
                            return Error(StatusCodes.Status400BadRequest, "Invalid JSON Patch document: not an array.");
                        }

                        if (EnforceSchema && FindSchemaErrors(write.Key, patch) is { Count: > 0 } errors)
                        {
                            return SchemaConflict(write, errors);
                        }

                        Stage.PatchConfiguration(write.Key, patch);

                        return Json(StatusCodes.Status200OK, new JObject
                        {
                            ["AnnotationKey"] = write.Key,
                            ["Version"] = Stage.GetVersion(write.Key),
                            ["Content"] = Stage.GetOwnConfiguration(write.Key),
                        });
                    }

                    case FakeWrite.AnnotationRoute:
                    {
                        if (write.Body is not JObject patch)
                        {
                            return Error(StatusCodes.Status400BadRequest, "The body is not a patch of an annotation.", ErrorCodes.PatchInvalid);
                        }

                        Stage.PatchAnnotation(write.Key, patch);
                        return Json(StatusCodes.Status200OK, Stage.GetAnnotation(write.Key));
                    }

                    default:
                    {
                        if (write.Body is not JObject pairWrite || pairWrite.Value<string>("Value") is not { } value)
                        {
                            return Error(StatusCodes.Status400BadRequest, "A body with Value is required.");
                        }

                        Stage.SetKeyValue(write.Key, value, pairWrite.Value<string>("ContentType"));
                        var pair = Stage.GetKeyValue(write.Key)!;

                        return Json(StatusCodes.Status200OK, new JObject
                        {
                            ["Key"] = pair.Key,
                            ["Protection"] = pair.Protection.ToString(),
                            ["IsSecret"] = false,
                            ["Value"] = pair.Value,
                            ["ContentType"] = pair.ContentType,
                            ["IsReference"] = false,
                            ["Version"] = pair.Version,
                            ["IsDeleted"] = false,
                        });
                    }
                }
            }
            catch (ConfigurationNotFoundException exception)
            {
                return Error(StatusCodes.Status404NotFound, exception.Message);
            }
            catch (JsonPatchException exception)
            {
                return Error(StatusCodes.Status400BadRequest, exception.Message, exception.ErrorCode);
            }
            catch (NotFoundException exception)
            {
                return Error(StatusCodes.Status404NotFound, exception.Message, exception.ErrorCode);
            }
            catch (InvalidInputException exception)
            {
                return Error(StatusCodes.Status400BadRequest, exception.Message, exception.ErrorCode);
            }
            catch (AccessDeniedException exception)
            {
                return Error(StatusCodes.Status403Forbidden, exception.Message, exception.ErrorCode);
            }
        }
    }

    // As the API checks a patch: the stored document with the patch applied, against the schema, before anything is
    // written. A patch that changes nothing is not checked. An error is "{path}: {kind}", as the API writes it.
    private List<string> FindSchemaErrors(string key, JArray patch)
    {
        if (!string.Equals(key, SchemaKey, StringComparison.Ordinal))
        {
            return [];
        }

        var stored = Stage.GetOwnConfiguration(key);

        // the platform's patch is asynchronous, though it works in memory only; on the pool, as the stage runs it
        var patched = Task.Run(() => stored.ApplyPatch(patch)).GetAwaiter().GetResult();

        return JToken.DeepEquals(stored, patched)
            ? []
            : [.. _schema.Validate(patched.ToString(Formatting.None)).Select(error => $"{error.Path}: {error.Kind}")];
    }

    private sealed class Rule(Func<FakeWrite, bool> matches, FakeReaction reaction)
    {
        public Func<FakeWrite, bool> Matches { get; } = matches;

        public FakeReaction Reaction { get; } = reaction;

        public int Left { get; set; }
    }
}

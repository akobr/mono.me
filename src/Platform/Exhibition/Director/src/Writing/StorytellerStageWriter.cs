using System.Text.Json;

using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.Hosting;
using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Storyteller.Sdk;
using _42.Platform.Storyteller.Sdk.Credentials;

using Microsoft.Extensions.Options;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Director.Writing;

// The writes of the stage through the SDK's typed clients, as the machine of the Director. The clients carry no
// resilience handler: an attempt timeout of a handler would drop the answer of a write that the API still completes.
// The timeout here ends one attempt, and the stage sends the write again, which is safe because every write is
// idempotent.
internal sealed class StorytellerStageWriter : IStageWriter
{
    private readonly IServiceProvider _services;
    private readonly StageMachine _machine;
    private readonly DirectorStageOptions _stage;
    private readonly TimeProvider _time;
    private readonly ILogger<StorytellerStageWriter> _logger;

    public StorytellerStageWriter(
        IServiceProvider services,
        StageMachine machine,
        IOptions<DirectorStageOptions> stage,
        TimeProvider time,
        ILogger<StorytellerStageWriter> logger)
    {
        _services = services;
        _machine = machine;
        _stage = stage.Value;
        _time = time;
        _logger = logger;
    }

    public bool IsReady => _machine.IsReady;

    public async Task<WriteAttempt> SendAsync(PlannedWrite write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);

        if (!IsReady)
        {
            throw new InvalidOperationException("The Director has no endpoint or no credential of the platform, so it cannot write.");
        }

        var capture = WriteCapture.Begin();
        var at = _time.GetUtcNow();
        var started = _time.GetTimestamp();
        string? failure = null;
        string? detail = null;
        var verdict = WriteVerdict.Transient;

        // On the clock of the service, so a test decides when an attempt has taken too long.
        using var timeout = new CancellationTokenSource(StageTiming.AttemptTimeout, _time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        try
        {
            await CallAsync(write, attempt.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (capture.Status is not null)
        {
            // The platform answered, and its status decides. What the SDK made of the body does not matter here.
            _logger.LogDebug("The SDK threw {Exception} for the answer {Status} of {Method} {Path}", exception.GetType().Name, capture.Status, write.Method, write.Path);
        }
        catch (OperationCanceledException)
        {
            failure = WriteAttempt.TimeoutCode;
        }
        catch (StorytellerAuthenticationException exception)
        {
            // The credential got no token. Its message names variables and URLs, never a secret.
            failure = WriteAttempt.UnreachableCode;
            verdict = exception.IsTransient ? WriteVerdict.Transient : WriteVerdict.Denied;
            detail = $"The machine got no token ({exception.Reason}): {exception.Message}";
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            failure = WriteAttempt.UnreachableCode;
            detail = exception.Message;
        }
        catch (Exception exception)
        {
            // Not a failure of the network: sending again would fail the same way.
            failure = WriteAttempt.FailedCode;
            verdict = WriteVerdict.Rejected;
            _logger.LogError(exception, "The write {Method} {Path} failed before the platform answered", write.Method, write.Path);
        }
        finally
        {
            WriteCapture.End();
        }

        var result = new WriteAttempt(
            capture.Status is { } status ? Judge(status) : verdict,
            capture.Request ?? write.ToView(),
            capture.Status ?? WriteAttempt.NoAnswer,
            capture.Status is null ? failure : capture.Code,
            capture.Message,
            write.Kind == WriteKind.ConfigurationPatch && capture.Status is >= 200 and < 300 ? capture.Version : null,
            at,
            _time.GetElapsedTime(started));

        Log(result, detail ?? result.Message);
        return result;
    }

    // 408, 429 and 5xx are worth another attempt; 401 and 403 say that the machine may not write; 409 is a refusal of
    // the value; any other answer below 200 or from 300 is final.
    private static WriteVerdict Judge(int status)
    {
        return status switch
        {
            >= 200 and < 300 => WriteVerdict.Accepted,
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => WriteVerdict.Denied,
            StatusCodes.Status408RequestTimeout or StatusCodes.Status429TooManyRequests or >= 500 => WriteVerdict.Transient,
            StatusCodes.Status409Conflict => WriteVerdict.Refused,
            _ => WriteVerdict.Rejected,
        };
    }

    // The body as the catalog has it: explicit nulls stay (a merge patch clears with null), and a text that looks like
    // a date stays a text.
    private static JToken ToToken(JsonElement body)
    {
        using var reader = new JsonTextReader(new StringReader(body.GetRawText()))
        {
            DateParseHandling = DateParseHandling.None,
            FloatParseHandling = FloatParseHandling.Decimal,
        };

        return JToken.Load(reader);
    }

    // A typed client per write: the factory then gives it a handler that is still fresh.
    private async Task CallAsync(PlannedWrite write, CancellationToken cancellationToken)
    {
        switch (write.Kind)
        {
            case WriteKind.ConfigurationPatch:
                await _services.GetRequiredService<IConfigurationsApiClient>()
                    .PatchConfigurationAsync(_stage.Organization, _stage.Project, _stage.View, write.Key, force: null, ToToken(write.Body), cancellationToken);
                break;

            case WriteKind.AnnotationPatch:
                await _services.GetRequiredService<IAnnotationsApiClient>()
                    .PatchAnnotationVersionedAsync(_stage.Organization, _stage.Project, _stage.View, write.Key, ToToken(write.Body), ifMatch: null, cancellationToken);
                break;

            default:
                await _services.GetRequiredService<IKeyValuesApiClient>()
                    .SetKeyValueAsync(_stage.Organization, _stage.Project, _stage.View, write.Key, ToKeyValueWrite(write.Body), cancellationToken);
                break;
        }
    }

    private static KeyValueWrite ToKeyValueWrite(JsonElement body)
    {
        return new KeyValueWrite
        {
            Value = body.GetProperty("Value").GetString(),
            ContentType = body.GetProperty("ContentType").GetString(),
        };
    }

    // One line per attempt. What the platform said, or why it could not be reached, goes to the log only.
    private void Log(WriteAttempt attempt, string? detail)
    {
        var level = attempt.Verdict switch
        {
            WriteVerdict.Accepted => LogLevel.Information,
            WriteVerdict.Denied or WriteVerdict.Rejected => LogLevel.Error,
            _ => LogLevel.Warning,
        };

        _logger.Log(
            level,
            "Write {Method} {Path}: {Status} {Code} in {Duration} ms ({Verdict}) {Detail}",
            attempt.Request.Method,
            attempt.Request.Path,
            attempt.Status,
            attempt.Code,
            (long)attempt.Duration.TotalMilliseconds,
            attempt.Verdict,
            attempt.Verdict == WriteVerdict.Accepted ? null : detail);
    }
}

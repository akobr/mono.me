using System.Text.Json;

namespace _42.Platform.Exhibition.Director.Writing;

// Records a write as it really went out and what really came back, for the script that the SPA shows: the method, the
// path and the body of the request, and of the answer the status, the ErrorCode, the Message (with the first error of
// a schema that refused the write) and the version of a configuration. It never reads a header of the request, so the
// machine's Authorization stays where it is, and it keeps no other part of an answer.
//
// It stands outside the credential's handler: an answer that the credential sent again after a 401 is one answer here.
internal sealed class WriteRecordingHandler : DelegatingHandler
{
    // An answer to a write of the stage is a small document. More than this is not one.
    private const int MaxAnswerBytes = 4 * 1024 * 1024;

    private const int MaxCodeLength = 64;
    private const int MaxMessageLength = 300;

    private const string ErrorCodeMember = "ErrorCode";
    private const string MessageMember = "Message";
    private const string VersionMember = "Version";

    // Of a schema's refusal (SchemaValidationErrorResponse): the documents that do not comply, and in each the errors.
    private const string ErrorsMember = "Errors";

    private readonly string _basePath;

    // basePath: the path of the API's base without a slash at its end, as /api.
    public WriteRecordingHandler(string basePath)
    {
        _basePath = basePath;
    }

    // The text of the platform for a visitor's eyes: cut, and without control characters.
    internal static string? CleanMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        var text = message.Length > MaxMessageLength ? message[..MaxMessageLength] : message;

        return string.Create(text.Length, text, static (span, source) =>
        {
            for (var index = 0; index < source.Length; index++)
            {
                span[index] = char.IsControl(source[index]) ? ' ' : source[index];
            }
        });
    }

    // The words of an answer: its Message, and after it the first error of the schema when a schema refused the write.
    //
    // The platform answers every schema violation with 409 and the same sentence, which names neither the value nor
    // the rule. Those are in the errors of the answer, one text per violation in the platform's own words, as
    // "#/hr.survivalTracking.livesPerEmployee: NumberTooBig": the path of the value and what is wrong with it. A Refused
    // step is there to teach exactly that, so the first one follows the sentence. Nothing else of the body is taken:
    // not the other errors, and not the annotation and the view that they name.
    internal static string? DescribeAnswer(int status, JsonElement answer)
    {
        var message = answer.TryGetProperty(MessageMember, out var member) && member.ValueKind == JsonValueKind.String
            ? member.GetString()
            : null;

        if (status != StatusCodes.Status409Conflict || FirstSchemaError(answer) is not { } error)
        {
            return CleanMessage(message);
        }

        return CleanMessage(string.IsNullOrWhiteSpace(message) ? error : $"{message.TrimEnd()} {error.TrimStart()}");
    }

    // An ErrorCode is a word of the platform, as AnnotationNotFound or format.rule. Anything else is not shown.
    internal static string? CleanCode(string? code)
    {
        var isWord = !string.IsNullOrEmpty(code)
            && code.Length <= MaxCodeLength
            && code.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_');

        return isWord ? code : null;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var capture = WriteCapture.Current;

        if (capture is null)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        capture.Request = await DescribeAsync(request, cancellationToken);

        var response = await base.SendAsync(request, cancellationToken);
        capture.Status = (int)response.StatusCode;

        await ReadAnswerAsync(response, capture, cancellationToken);
        return response;
    }

    private static async Task ReadAnswerAsync(HttpResponseMessage response, WriteCapture capture, CancellationToken cancellationToken)
    {
        // Buffered, so the SDK reads the same answer after this.
        await response.Content.LoadIntoBufferAsync(MaxAnswerBytes, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        if (ParseOrNull(text) is not { ValueKind: JsonValueKind.Object } answer)
        {
            return;
        }

        if (answer.TryGetProperty(ErrorCodeMember, out var code) && code.ValueKind == JsonValueKind.String)
        {
            capture.Code = CleanCode(code.GetString());
        }

        capture.Message = DescribeAnswer((int)response.StatusCode, answer);

        if (answer.TryGetProperty(VersionMember, out var version) && version.ValueKind == JsonValueKind.Number && version.TryGetInt64(out var number))
        {
            capture.Version = number;
        }
    }

    // The first text among the errors of the first document that has one: Errors[n].Errors[m]. Null for an answer of
    // another shape, which is every answer but a schema's refusal.
    private static string? FirstSchemaError(JsonElement answer)
    {
        if (!answer.TryGetProperty(ErrorsMember, out var documents) || documents.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var document in documents.EnumerateArray())
        {
            if (document.ValueKind != JsonValueKind.Object
                || !document.TryGetProperty(ErrorsMember, out var errors)
                || errors.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var error in errors.EnumerateArray())
            {
                if (error.ValueKind == JsonValueKind.String && error.GetString() is { } text && !string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }

        return null;
    }

    // Null for a text that is not JSON: an answer of a proxy, or no body at all.
    private static JsonElement? ParseOrNull(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<WriteRequestView> DescribeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        JsonElement? body = null;
        string? contentType = null;

        if (request.Content is not null)
        {
            // The SDK sends a text that it has in memory, so reading it here takes nothing from the request.
            contentType = request.Content.Headers.ContentType?.MediaType;
            body = ParseOrNull(await request.Content.ReadAsStringAsync(cancellationToken));
        }

        return new WriteRequestView(request.Method.Method, GetPath(request.RequestUri), contentType, body);
    }

    // The path below the base of the API, as the catalog shows it: /v1/{organization}/{project}/{view}/...
    private string GetPath(Uri? uri)
    {
        var path = uri is { IsAbsoluteUri: true } ? uri.AbsolutePath : uri?.OriginalString ?? string.Empty;

        return _basePath.Length > 0 && path.StartsWith(_basePath + "/", StringComparison.Ordinal)
            ? path[_basePath.Length..]
            : path;
    }
}

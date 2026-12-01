using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Shared;

// Every error of a service is one shape, application/problem+json (RFC 9457):
// { "type", "title", "status", "code", "detail" } and then the members of the case, such as retryAfterSeconds.
// A client decides by the code. The type stays about:blank, so the title is the phrase of the status. The detail is a
// text of the service: never the text of an exception or of the platform's answer, which go to the log only.
public static class ExhibitionProblem
{
    public const string ContentType = "application/problem+json";

    public const string RetryAfterSecondsMember = "retryAfterSeconds";

    private const string TypeMember = "type";
    private const string TitleMember = "title";
    private const string StatusMember = "status";
    private const string CodeMember = "code";
    private const string DetailMember = "detail";

    private static readonly string[] OwnMembers = [TypeMember, TitleMember, StatusMember, CodeMember, DetailMember, RetryAfterSecondsMember];

    // For a minimal API endpoint. The extensions are more members of the body: their names are written as given, so
    // name them in camelCase; their values are written by the service's JSON options.
    public static IResult Result(int statusCode, string code, string detail, IReadOnlyDictionary<string, object?>? extensions = null)
    {
        return new ExhibitionProblemResult(statusCode, code, detail, extensions, retryAfter: null);
    }

    // A 429 of a limit of the service's own: the Retry-After header and retryAfterSeconds in the body, as the rate
    // limiter answers.
    public static IResult TooManyRequests(string code, string detail, TimeSpan retryAfter, IReadOnlyDictionary<string, object?>? extensions = null)
    {
        return new ExhibitionProblemResult(StatusCodes.Status429TooManyRequests, code, detail, extensions, retryAfter);
    }

    // For a middleware, which has no result to return.
    public static async Task WriteAsync(
        HttpContext context,
        int statusCode,
        string code,
        string detail,
        IReadOnlyDictionary<string, object?>? extensions = null,
        TimeSpan? retryAfter = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        // A context made by hand in a test has no services.
        var options = context.RequestServices?.GetService<IOptions<JsonOptions>>()?.Value.SerializerOptions ?? ExhibitionJson.Options;
        var body = JsonSerializer.SerializeToUtf8Bytes(ToJson(statusCode, code, detail, extensions, retryAfter, options), options);

        var response = context.Response;
        response.StatusCode = statusCode;
        response.ContentType = ContentType;

        if (retryAfter is { } wait)
        {
            response.Headers.RetryAfter = RetryAfterSeconds(wait).ToString(CultureInfo.InvariantCulture);
        }

        if (HttpMethods.IsHead(context.Request.Method))
        {
            return;
        }

        response.ContentLength = body.Length;
        await response.Body.WriteAsync(body, context.RequestAborted);
    }

    // Whole seconds, rounded up, and at least one: a client that waits this long is never too early.
    public static int RetryAfterSeconds(TimeSpan retryAfter)
    {
        return (int)Math.Clamp(Math.Ceiling(retryAfter.TotalSeconds), 1, int.MaxValue);
    }

    internal static JsonObject ToJson(
        int statusCode,
        string code,
        string detail,
        IReadOnlyDictionary<string, object?>? extensions,
        TimeSpan? retryAfter,
        JsonSerializerOptions options)
    {
        CheckExtensions(extensions);

        var problem = new JsonObject
        {
            [TypeMember] = "about:blank",
            [TitleMember] = ReasonPhrases.GetReasonPhrase(statusCode),
            [StatusMember] = statusCode,
            [CodeMember] = code,
            [DetailMember] = detail,
        };

        if (retryAfter is { } wait)
        {
            problem[RetryAfterSecondsMember] = RetryAfterSeconds(wait);
        }

        if (extensions is not null)
        {
            foreach (var (name, value) in extensions)
            {
                problem[name] = JsonSerializer.SerializeToNode(value, options);
            }
        }

        return problem;
    }

    // An extension never replaces a member of the shape: a client reads those before it knows the code.
    internal static void CheckExtensions(IReadOnlyDictionary<string, object?>? extensions)
    {
        var taken = extensions?.Keys.FirstOrDefault(name => OwnMembers.Contains(name, StringComparer.OrdinalIgnoreCase));

        if (taken is not null)
        {
            throw new ArgumentException($"The member '{taken}' belongs to the problem itself and cannot be an extension.", nameof(extensions));
        }
    }
}

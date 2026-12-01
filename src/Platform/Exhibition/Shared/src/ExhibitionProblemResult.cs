using Microsoft.AspNetCore.Http;

namespace _42.Platform.Exhibition.Shared;

// A problem as the result of a minimal API endpoint. ExhibitionProblem makes it; a test reads what it holds.
public sealed class ExhibitionProblemResult : IResult, IStatusCodeHttpResult, IContentTypeHttpResult
{
    internal ExhibitionProblemResult(int statusCode, string code, string detail, IReadOnlyDictionary<string, object?>? extensions, TimeSpan? retryAfter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(detail);
        ExhibitionProblem.CheckExtensions(extensions);

        StatusCode = statusCode;
        Code = code;
        Detail = detail;
        Extensions = extensions ?? new Dictionary<string, object?>();
        RetryAfter = retryAfter;
    }

    public int StatusCode { get; }

    int? IStatusCodeHttpResult.StatusCode => StatusCode;

    public string ContentType => ExhibitionProblem.ContentType;

    public string Code { get; }

    public string Detail { get; }

    public IReadOnlyDictionary<string, object?> Extensions { get; }

    public TimeSpan? RetryAfter { get; }

    public Task ExecuteAsync(HttpContext httpContext)
    {
        return ExhibitionProblem.WriteAsync(httpContext, StatusCode, Code, Detail, Extensions, RetryAfter);
    }
}

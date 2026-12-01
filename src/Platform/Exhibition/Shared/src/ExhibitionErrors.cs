using System.Text;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace _42.Platform.Exhibition.Shared;

// What a service answers when no endpoint wrote the error itself: an exception that nothing caught, and a status
// without a body (the 404 and 405 of the routing, the 400 and 415 of a body that cannot be read). Every text is fixed.
internal static class ExhibitionErrors
{
    public const string InternalErrorDetail = "Something broke on our side. It is not you.";

    // The text of the exception stays in the log, where the exception handler of ASP.NET Core writes it.
    public static Task HandleExceptionAsync(HttpContext context)
    {
        // The server refused to read the request (a body over its limit, a broken body): that is the caller's, and the
        // exception names its status. It is the one exception that is not logged (UseExhibitionService).
        var statusCode = context.Features.Get<IExceptionHandlerFeature>()?.Error is BadHttpRequestException refused
            ? refused.StatusCode
            : StatusCodes.Status500InternalServerError;

        return WriteAsync(context, statusCode);
    }

    public static Task HandleStatusCodeAsync(StatusCodeContext context)
    {
        return WriteAsync(context.HttpContext, context.HttpContext.Response.StatusCode);
    }

    public static (string Code, string Detail) Describe(int statusCode)
    {
        return statusCode switch
        {
            StatusCodes.Status400BadRequest => (ExhibitionErrorCodes.InvalidInput, "The request could not be read. Check its body."),
            StatusCodes.Status404NotFound => (ExhibitionErrorCodes.NotFound, "Nothing lives at this address."),
            StatusCodes.Status405MethodNotAllowed => (ExhibitionErrorCodes.MethodNotAllowed, "This address does not take that method."),
            StatusCodes.Status415UnsupportedMediaType => (CodeOf(statusCode), "The body must be JSON."),
            StatusCodes.Status429TooManyRequests => (ExhibitionErrorCodes.RateLimited, "That is a lot of requests. Try again in a moment."),
            StatusCodes.Status500InternalServerError => (ExhibitionErrorCodes.InternalError, InternalErrorDetail),
            >= 500 => (CodeOf(statusCode), "The service cannot answer right now. Try again in a moment."),
            _ => (CodeOf(statusCode), "The request was refused."),
        };
    }

    // The phrase of the status as one word: Unauthorized, Forbidden, Conflict, UnsupportedMediaType.
    private static string CodeOf(int statusCode)
    {
        var code = new StringBuilder();
        var startOfWord = true;

        foreach (var character in ReasonPhrases.GetReasonPhrase(statusCode))
        {
            if (!char.IsAsciiLetterOrDigit(character))
            {
                startOfWord = character is ' ' or '-';
                continue;
            }

            code.Append(startOfWord ? char.ToUpperInvariant(character) : character);
            startOfWord = false;
        }

        return code.Length == 0 ? "Error" : code.ToString();
    }

    private static Task WriteAsync(HttpContext context, int statusCode)
    {
        var (code, detail) = Describe(statusCode);
        return ExhibitionProblem.WriteAsync(context, statusCode, code, detail);
    }
}

using System.Net;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Binding;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Storyteller.Api.ErrorHandling;

public class ExceptionHandlingMiddleware : IFunctionsWorkerMiddleware
{
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(ILogger<ExceptionHandlingMiddleware> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    // The logging scope of the bearer middleware (DelegationLogScope) has ended when an exception reaches this middleware,
    // which sits outside it: each catch block opens it again, so a refusal or an error of a request through an actor
    // names the actor and the client app too.
    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (SecurityTokenException exception)
        {
            using var scope = DelegationLogScope.Begin(_logger, context);
            await ProcessSecurityExceptionAsync(context, exception);
        }
        catch (BindingEvaluationException exception)
        {
            using var scope = DelegationLogScope.Begin(_logger, context);
            await ProcessBindingEvaluationExceptionAsync(context, exception);
        }
        catch (Exception exception) when (ErrorResponseMapping.TryMap(exception, out var statusCode, out var errorResponse))
        {
            using var scope = DelegationLogScope.Begin(_logger, context);
            await ProcessClientErrorAsync(context, exception, statusCode, errorResponse);
        }
        catch (Exception exception)
        {
            using var scope = DelegationLogScope.Begin(_logger, context);

            if (exception is OperationCanceledException && context.CancellationToken.IsCancellationRequested)
            {
                // The invocation's token: the caller went away, the host drains the instance, or the host's functionTimeout
                // ran out (Application Insights keeps the Warning). Not a defect, so not an error (nor a Sentry event). A
                // cancellation of another token (e.g. an HttpClient or Cosmos timeout) stays an error.
                _logger.LogWarning(exception, "The invocation was cancelled.");
            }
            else
            {
                _logger.LogError(exception, "Error processing invocation");
            }

            var httpReqData = await context.GetHttpRequestDataAsync();

            if (httpReqData is null)
            {
                // a queue or timer invocation fails, so the runtime delivers it again
                throw;
            }

            var httpErrorResponse = httpReqData.CreateResponse(HttpStatusCode.InternalServerError);

            // TODO: [P3] https://github.com/Azure/azure-functions-dotnet-worker/issues/776
            await httpErrorResponse.WriteAsJsonAsync(
                new ErrorResponse
                {
                    Error = exception,
                    Message = exception.TryGetErrorMessage(),
                    Hint = exception.TryGetErrorHint(),
                    ErrorCode = exception.TryGetErrorCode(),
                });

            context.SetInvocationResult(httpErrorResponse);
        }
    }

    private async Task ProcessSecurityExceptionAsync(FunctionContext context, Exception exception)
    {
        var httpReqData = await context.GetHttpRequestDataAsync();

        if (httpReqData is null)
        {
            return;
        }

        _logger.LogWarning(exception, "Authentication failed at: {url}", httpReqData.Url.AbsolutePath);
        var httpUnauthorizedResponse = httpReqData.CreateResponse(HttpStatusCode.Unauthorized);
        context.SetInvocationResult(httpUnauthorizedResponse);
    }

    private async Task ProcessClientErrorAsync(FunctionContext context, Exception exception, HttpStatusCode statusCode, ErrorResponse errorResponse)
    {
        // A domain rule rejected the request: a client error. No exception details leave the API.
        _logger.LogWarning(
            "Request rejected with {StatusCode} ({ErrorCode}): {Message}",
            (int)statusCode,
            errorResponse.ErrorCode,
            exception.Message);
        var httpReqData = await context.GetHttpRequestDataAsync();

        if (httpReqData is null)
        {
            return;
        }

        var httpErrorResponse = httpReqData.CreateResponse(statusCode);

        // 503 and 429 say when to come back.
        var retryAfter = exception switch
        {
            ServiceUnavailableException e => e.RetryAfter,
            TooManyRequestsException e => e.RetryAfter,
            _ => null,
        };

        if (retryAfter is { } delay)
        {
            httpErrorResponse.Headers.Add("Retry-After", ((int)Math.Ceiling(delay.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (exception is StepUpRequiredException stepUp)
        {
            httpErrorResponse.Headers.Add("WWW-Authenticate", StepUpChallenge.Format(stepUp.MaxAgeSeconds));
        }

        await httpErrorResponse.WriteAsJsonAsync(errorResponse);
        context.SetInvocationResult(httpErrorResponse);
    }

    private async Task ProcessBindingEvaluationExceptionAsync(FunctionContext context, BindingEvaluationException exception)
    {
        // The binding's own content cannot be evaluated: a client error. No exception details leave the API.
        // The log carries metadata only: an engine's message can hold an evaluated value, even a secret.
        if (exception is EvaluationLimitExceededException limit)
        {
            _logger.LogWarning(
                "Binding limit {Kind} ({Limit}) exceeded ({ErrorCode}) at {Path}.",
                limit.Kind,
                limit.Limit,
                exception.TryGetErrorCode(),
                exception.Path);
        }
        else
        {
            _logger.LogWarning(
                "Binding evaluation failed ({ErrorCode}) at {Path}.",
                exception.TryGetErrorCode(),
                exception.Path);
        }
        var httpReqData = await context.GetHttpRequestDataAsync();

        if (httpReqData is null)
        {
            return;
        }

        var httpErrorResponse = httpReqData.CreateResponse(HttpStatusCode.UnprocessableEntity);
        await httpErrorResponse.WriteAsJsonAsync(
            new ErrorResponse
            {
                Message = exception.TryGetErrorMessage(),
                Hint = exception.TryGetErrorHint(),
                ErrorCode = exception.TryGetErrorCode(),
            });

        context.SetInvocationResult(httpErrorResponse);
    }
}

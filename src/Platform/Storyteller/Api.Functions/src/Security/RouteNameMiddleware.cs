using System.Globalization;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;

namespace _42.Platform.Storyteller.Api.Security;

// The organization, project and view of every route are names (RouteNames): a request that names something else is
// refused with 400 InvalidName before any credential or storage is read, in every build and for anonymous requests too
// (the answer is about the address only). The values come from the binding data of the invocation, the source the worker
// binds the handler's route parameters from; a name parameter of the route without a value is refused like an invalid one.
// Registered inside ExceptionHandlingMiddleware, which answers the refusal, and before MachineAuthenticationMiddleware.
public class RouteNameMiddleware : IFunctionsWorkerMiddleware
{
    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        var parameters = RouteNames.Of(context.FunctionDefinition.Name);

        if (parameters.Count > 0)
        {
            var data = context.BindingContext.BindingData;

            foreach (var parameter in parameters)
            {
                RouteNames.Ensure(parameter, data.TryGetValue(parameter, out var value) ? AsString(value) : null);
            }
        }

        await next(context);
    }

    private static string? AsString(object? value)
    {
        return value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}

using _42.Platform.Storyteller.Accessing;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.Security;

// The allow-list of the functions a machine may call: a request with a machine identity passes only to a function marked
// [MachineAllowed] (FunctionCallers); any other is refused with 403 AccessDenied before the function runs, in every build.
// Registered after MachineAuthenticationMiddleware and BearerAuthenticationMiddleware, which store the identity, and
// inside ExceptionHandlingMiddleware, which answers the refusal. Users, anonymous requests, timers and queues have no
// machine identity and pass unchanged. The host names the function, so a request cannot choose the name. What the machine
// may do in an allowed function, its scopes and its annotation restriction, the handler decides.
public class MachineAllowListMiddleware : IFunctionsWorkerMiddleware
{
    private readonly ILogger<MachineAllowListMiddleware> _logger;

    public MachineAllowListMiddleware(ILogger<MachineAllowListMiddleware> logger)
    {
        _logger = logger;
    }

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        if (context.Items.TryGetValue(FunctionContextItemKeys.MachineIdentity, out var machineId))
        {
            var functionName = context.FunctionDefinition.Name;

            if (!FunctionCallers.MayMachineCall(functionName))
            {
                _logger.LogWarning(
                    "A request {FunctionName} of the machine {MachineId} is refused: the function is not open to machines",
                    functionName,
                    machineId);
                throw new AccessDeniedException(FunctionCallers.MachineRefusalOf(functionName));
            }
        }

        await next(context);
    }
}

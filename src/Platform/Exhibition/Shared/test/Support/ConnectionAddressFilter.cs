using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace _42.Platform.Exhibition.Shared.UnitTests.Support;

// The test server has no connection, so no remote address. This gives every request one, before the pipeline of the
// service: the address of the proxy in front of it.
internal sealed class ConnectionAddressFilter(IPAddress address) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress = address;
                return following(context);
            });

            next(app);
        };
    }
}

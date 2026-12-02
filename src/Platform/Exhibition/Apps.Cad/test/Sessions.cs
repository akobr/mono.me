using _42.Platform.Exhibition.Apps.Shared;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// The sessions that LooneyCAD holds, for the tests that count them.
internal static class Sessions
{
    public static int Count(ExhibitionAppHost host)
    {
        return host.Services.GetRequiredService<SessionStore<CadState>>().Count;
    }
}

using System;
using System.Collections.Generic;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// How a test wants the service and its world. The defaults are the exhibition as it stands: the stage at its
// baseline, a platform that answers, no Director, and the first of December 2026 at ten.
internal sealed class ExhibitionAppHostOptions
{
    // Whether _baseline.json is applied to the stage before the service starts.
    public bool Baseline { get; set; } = true;

    // Whether STORYTELLER_ENDPOINT is set, to the fake API.
    public bool Endpoint { get; set; } = true;

    // STORYTELLER_KEY: null is the key of the application's Solution in the view of the stage, empty is not set.
    public string? Key { get; set; }

    // Whether Exhibition:Director:Url is set, to the fake Director.
    public bool Director { get; set; }

    public string Environment { get; set; } = "Production";

    // Kestrel on a free port of the loopback instead of the test server, which has no limit of a body. Only for a
    // service that the host builds itself, as the sample application.
    public bool RealServer { get; set; }

    // More settings of the service, as Exhibition:Refresh:AlwaysLive.
    public Dictionary<string, string?> Settings { get; } = new(StringComparer.OrdinalIgnoreCase);

    // More services, after the application's own and the host's.
    public Action<IServiceCollection>? Services { get; set; }

    // Changes of the stage before the service starts, after the baseline.
    public Action<ExhibitStage>? Stage { get; set; }
}

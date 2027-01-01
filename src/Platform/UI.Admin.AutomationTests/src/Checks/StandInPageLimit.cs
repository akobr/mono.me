using TUnit.Core.Interfaces;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// How many checks of the category ChromiumChecks run at once: each starts a Chromium of its own (StandInPage). All of them
// at once keep the computer so busy that an action of a page object, which has 2 s here, ends with its timeout.
public sealed class StandInPageLimit : IParallelLimit
{
    public int Limit => Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
}

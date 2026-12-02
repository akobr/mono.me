using System.IO.Abstractions;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// The two scenarios of the catalog that a visitor watches at the ledge, played with the writes of their own files:
// what the Director sends is what a simulation shows, and the restore puts the ledge back. The settings that the
// catalog names are checked in CatalogTests; this is the application itself.
public class ScenarioTests
{
    // "Let the anvil hang": the Department's delay goes from three seconds to eight, and the anvil with it. Gravity
    // stays zero, so the anvil still drifts off.
    [Fact]
    public async Task HangTime_LetsTheAnvilHangForEightSeconds()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        var before = await CadHost.DropAsync(host, "anvil-1t", session);

        Play(host, "hang-time", write => write.Apply);
        var during = await CadHost.DropAsync(host, "anvil-1t", session);

        Play(host, "hang-time", write => write.Restore!.Value);
        var after = await CadHost.DropAsync(host, "anvil-1t", session);

        new[] { before, during, after }.Select(result => result.GetProperty("hangTimeMs").GetInt32()).ShouldBe([3000, 8000, 3000]);
        new[] { before, during, after }.ShouldAllBe(result => result.GetProperty("suspended").GetBoolean() && !result.GetProperty("falls").GetBoolean());
        after.GetRawText().ShouldBe(before.GetRawText());
    }

    // "Turn gravity on": the Application says 9.81 itself, and a part falls where it drifted off before.
    [Theory]
    [InlineData("anvil-1t", true)]
    [InlineData("grand-piano", true)]
    [InlineData("dehydrated-boulder", false)]
    public async Task GravityOn_MakesAPartFall(string part, bool suspended)
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        var before = await CadHost.DropAsync(host, part, session);

        Play(host, "gravity-on", write => write.Apply);
        var during = await CadHost.DropAsync(host, part, session);

        Play(host, "gravity-on", write => write.Restore!.Value);
        var after = await CadHost.DropAsync(host, part, session);

        new[] { before, during, after }.Select(result => result.GetProperty("falls").GetBoolean()).ShouldBe([false, true, false]);
        new[] { before, during, after }.ShouldAllBe(result => result.GetProperty("suspended").GetBoolean() == suspended);
        during.GetProperty("fallMs").GetInt32().ShouldBe(2019);
        during.GetProperty("verdict").GetString().ShouldBe(suspended ? LedgeSimulation.HeldThenFell : LedgeSimulation.FellAtOnce);
        after.GetRawText().ShouldBe(before.GetRawText());
    }

    // The writes of every step of a scenario, as the Director sends them, and then the application's next read.
    private static void Play(ExhibitionAppHost host, string scenario, Func<ScenarioWrite, JsonElement> body)
    {
        foreach (var step in ScenarioCatalog.Load(new FileSystem()).Find(scenario).Steps)
        {
            ScenarioCatalog.Apply(host.Stage, step.Write, body(step.Write)).ShouldBeTrue($"The write of the step '{step.Id}' of '{scenario}' changed nothing on the stage.");
        }

        host.Advance(ExhibitionAppHost.PastIdle);
    }
}

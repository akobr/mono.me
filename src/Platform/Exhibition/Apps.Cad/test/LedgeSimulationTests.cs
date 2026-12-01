using System.Text.Json;

using _42.Platform.Exhibition.Shared;

namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// The simulation by itself, for what no valid configuration of the stage gets to: documents with parts missing, and
// numbers at their ends. The cases that a configuration makes are in SimulationTests, through the application.
public class LedgeSimulationTests
{
    private static readonly JobSettings Worker = new(new JobScanSettings(["anvil", "piano"], 100, 2), new JobSuspendSettings("user_looked_down", 3000), "let-go");

    [Theory]
    [InlineData(9.81, 2019)]
    [InlineData(1.62, 4969)]
    [InlineData(24.79, 1270)]
    [InlineData(40, 1000)]
    [InlineData(0.001, 200_000)]
    public void AFallFromTheLedge_TakesTheRootOfTwiceTheHeightByTheGravity(double gravity, int fallMs)
    {
        LedgeSimulation.FallMs(gravity).ShouldBe(fallMs);
        LedgeSimulation.Drop("anvil-1t", Settings(gravity, Worker)).FallMs.ShouldBe(fallMs);
    }

    // A gravity next to nothing makes a fall of ages, and a gravity beyond everything none at all. Both are numbers.
    [Theory]
    [InlineData(4e-12, int.MaxValue)]
    [InlineData(double.Epsilon, int.MaxValue)]
    [InlineData(double.MaxValue, 0)]
    public void AFallAtTheEndsOfTheNumbers_StaysANumber(double gravity, int fallMs)
    {
        var result = LedgeSimulation.Drop("anvil-1t", Settings(gravity, Worker));

        result.Falls.ShouldBeTrue();
        result.FallMs.ShouldBe(fallMs);
    }

    // No gravity in the document is no gravity, and so is one below zero: the part drifts off.
    [Theory]
    [InlineData(null)]
    [InlineData(0d)]
    [InlineData(-9.81)]
    public void WithoutGravity_APartDriftsOff(double? gravity)
    {
        var result = LedgeSimulation.Drop("anvil-1t", Settings(gravity, Worker));

        result.Falls.ShouldBeFalse();
        result.FallMs.ShouldBeNull();
        result.Verdict.ShouldBe(LedgeSimulation.HeldThenDrifted);
    }

    [Fact]
    public void ATenantWithoutSimulationSettings_HasNoGravity()
    {
        var result = LedgeSimulation.Drop("anvil-1t", Settings(null, Worker) with { Simulation = null });

        result.Falls.ShouldBeFalse();
        result.Suspended.ShouldBeTrue();
    }

    // The worker holds a part of a kind on its list that weighs at least its minimum.
    [Theory]
    [InlineData("anvil-1t", 100, true)]
    [InlineData("anvil-1t", 1000, true)]
    [InlineData("anvil-1t", 1001, false)]
    [InlineData("grand-piano", 480, true)]
    [InlineData("grand-piano", 481, false)]
    [InlineData("safe", 1, false)]
    [InlineData("dehydrated-boulder", 1, false)]
    [InlineData("rubber-chicken", 1, false)]
    public void TheWorker_HoldsAListedKindOfEnoughWeight(string part, int minWeightKg, bool suspended)
    {
        var job = Worker with { Scan = Worker.Scan! with { MinWeightKg = minWeightKg } };

        var result = LedgeSimulation.Drop(part, Settings(0, job));

        result.Suspended.ShouldBe(suspended);
        result.HangTimeMs.ShouldBe(suspended ? 3000 : 0);
        result.Verdict.ShouldBe(suspended ? LedgeSimulation.HeldThenDrifted : LedgeSimulation.DriftedAtOnce);
    }

    // A tenant without a worker (its JobInstance could not be read), and JobInstances with parts missing.
    [Fact]
    public void AWorkerWithPartsMissing_HoldsWhatItStillCan()
    {
        var noScan = Worker with { Scan = null };
        var noObjects = Worker with { Scan = new JobScanSettings(null, 100, 2) };
        var noMinimum = Worker with { Scan = new JobScanSettings(["anvil", "boulder"], null, 2) };
        var noSuspend = Worker with { Suspend = null };
        var noHangTime = Worker with { Suspend = new JobSuspendSettings("user_looked_down", null) };
        var negativeHangTime = Worker with { Suspend = new JobSuspendSettings("user_looked_down", -5) };

        LedgeSimulation.Drop("anvil-1t", Settings(0, null)).Suspended.ShouldBeFalse();
        LedgeSimulation.Drop("anvil-1t", Settings(0, noScan)).Suspended.ShouldBeFalse();
        LedgeSimulation.Drop("anvil-1t", Settings(0, noObjects)).Suspended.ShouldBeFalse();

        // Without a minimum, every object of a listed kind is heavy enough: also a boulder of two kilograms.
        LedgeSimulation.Drop("dehydrated-boulder", Settings(0, noMinimum)).Suspended.ShouldBeTrue();
        LedgeSimulation.Drop("grand-piano", Settings(0, noMinimum)).Suspended.ShouldBeFalse();

        // Held, but for no time: the worker lets go at once.
        foreach (var job in new[] { noSuspend, noHangTime, negativeHangTime })
        {
            var result = LedgeSimulation.Drop("anvil-1t", Settings(0, job));

            result.Suspended.ShouldBeTrue();
            result.HangTimeMs.ShouldBe(0);
        }
    }

    [Fact]
    public void TheVerdict_SaysWhichOfTheFourWaysItWent()
    {
        var held = Settings(9.81, Worker);
        var notHeld = Settings(9.81, null);

        LedgeSimulation.Drop("anvil-1t", held).Verdict.ShouldBe(LedgeSimulation.HeldThenFell);
        LedgeSimulation.Drop("anvil-1t", held with { Simulation = new SimulationSettings(0, null, null, null, null) }).Verdict.ShouldBe(LedgeSimulation.HeldThenDrifted);
        LedgeSimulation.Drop("anvil-1t", notHeld).Verdict.ShouldBe(LedgeSimulation.FellAtOnce);
        LedgeSimulation.Drop("anvil-1t", notHeld with { Simulation = new SimulationSettings(0, null, null, null, null) }).Verdict.ShouldBe(LedgeSimulation.DriftedAtOnce);

        string[] verdicts = [LedgeSimulation.HeldThenFell, LedgeSimulation.HeldThenDrifted, LedgeSimulation.FellAtOnce, LedgeSimulation.DriftedAtOnce];

        verdicts.Distinct().Count().ShouldBe(4);
        verdicts.ShouldAllBe(verdict => verdict.EndsWith('.') && !verdict.Contains('{'));
    }

    // The drawing is the tenant's rendering; a tenant without one is drawn plainly.
    [Fact]
    public void TheDrawing_IsTheRenderingOfTheTenant()
    {
        var rendered = Settings(0, Worker) with { Rendering = new RenderingSettings("raytracer", 1024, true, "cel-shaded", null) };

        LedgeSimulation.Drop("safe", rendered).Drawing.ShouldBe(new Drawing("cel-shaded", true, false));
        LedgeSimulation.Drop("safe", Settings(0, Worker)).Drawing.ShouldBe(new Drawing(null, false, false));
    }

    // The visitor's state is written with the nulls of the services' JSON. A fall that did not happen and a style
    // that the tenant does not have are absent there too, as they are in the result.
    [Fact]
    public void InTheState_AMissingFallAndAMissingStyle_AreAbsent()
    {
        var drifting = LedgeSimulation.Drop("anvil-1t", Settings(0, Worker));
        var falling = LedgeSimulation.Drop("anvil-1t", Settings(9.81, Worker) with { Rendering = new RenderingSettings(null, null, true, "cel-shaded", true) });

        JsonSerializer.Serialize(new CadState([drifting, falling]), ExhibitionJson.Options).ShouldBe(
            $$"""{"simulations":[{"part":"anvil-1t","kind":"anvil","weightKg":1000,"suspended":true,"hangTimeMs":3000,"falls":false,"drawing":{"outlines":false,"speedLines":false},"verdict":"{{LedgeSimulation.HeldThenDrifted}}"},{"part":"anvil-1t","kind":"anvil","weightKg":1000,"suspended":true,"hangTimeMs":3000,"falls":true,"fallMs":2019,"drawing":{"style":"cel-shaded","outlines":true,"speedLines":true},"verdict":"{{LedgeSimulation.HeldThenFell}}"}]}""");
    }

    // A tenant with nothing but a gravity and a worker.
    private static CadSettings Settings(double? gravity, JobSettings? job)
    {
        return new CadSettings(
            null,
            null,
            new SimulationSettings(gravity, null, null, null, null),
            null,
            null,
            ["anvil-1t"],
            null,
            null,
            null,
            null,
            null,
            job);
    }
}

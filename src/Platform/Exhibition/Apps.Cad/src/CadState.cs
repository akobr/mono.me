namespace _42.Platform.Exhibition.Apps.Cad;

// What a visitor did in a tenant: the last five simulations, the oldest first, each as it was answered.
public sealed record CadState(IReadOnlyList<SimulationResult> Simulations);

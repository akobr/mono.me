namespace _42.Platform.Exhibition.Apps.Cad;

// physics of the Company and the Department: the gravity here is a policy in words ("optional"), not a number, and
// the delay is how long gravity waits at Anvil Logistics. The JobInstance binds its hang time to that delay.
public sealed record PhysicsSettings(string? Gravity, int? GravityDelayMs);

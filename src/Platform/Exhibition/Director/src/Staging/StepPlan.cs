using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.Writing;

namespace _42.Platform.Exhibition.Director.Staging;

// A step of the catalog with its two calls of the platform.
internal sealed record StepPlan(ScenarioStep Step, PlannedWrite Apply, PlannedWrite? Restore);

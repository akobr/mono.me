namespace _42.Platform.Exhibition.Director.Endpoints;

// The body of POST /api/runs. A visitor chooses the id of a scenario and nothing else: every value that is written
// comes from the catalog.
internal sealed record StartRunRequest(string? Scenario);

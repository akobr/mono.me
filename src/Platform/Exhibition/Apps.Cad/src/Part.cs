namespace _42.Platform.Exhibition.Apps.Cad;

// What the application knows of a part of the catalog: what kind of object it is, for the worker's scan, and what it
// weighs.
internal sealed record Part(string Kind, int WeightKg);

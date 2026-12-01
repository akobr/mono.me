namespace _42.Platform.Exhibition.Director.Visitors;

// The visitor of a request, or the problem to answer instead.
internal readonly record struct VisitorResult(string? Visitor, IResult? Problem);

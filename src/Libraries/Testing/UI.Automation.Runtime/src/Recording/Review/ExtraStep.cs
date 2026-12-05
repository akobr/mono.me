namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// A step of the test that names no step of the case (no number, or one the case does not have).
public sealed record ExtraStep(int? CaseStep, string Title);

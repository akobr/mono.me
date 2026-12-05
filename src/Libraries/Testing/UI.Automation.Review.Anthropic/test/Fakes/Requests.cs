namespace _42.Testing.UI.Automation.Review.Anthropic.UnitTests.Fakes;

// A recorded test of the admin UI against a case of three steps: step 1 with a verification, step 2 without one, step 3
// not narrated, and a test step that names no case step.
internal static class Requests
{
    public static TestCaseDetails Case { get; } = new(
        "112",
        "Filters build the query on a phone",
        new Uri("https://app.testiny.io/2SP/testcases/tc/112"),
        [
            new TestCaseStep(1, "Click \"Filters\"", "Bottom sheet \"Filters\" is shown"),
            new TestCaseStep(2, "Pick the type \"Subject\"", "The URL gets q=type:sbt"),
            new TestCaseStep(3, "Click \"Apply\"", "The grid shows only subjects"),
        ]);

    public static TestIdentity Test { get; } = new(
        "Tests/AnnotationFilterTests/AnnotationFilter_PhoneSheet_BuildsTheQuery",
        "AnnotationFilter_PhoneSheet_BuildsTheQuery",
        "Tests.AnnotationFilterTests",
        "AnnotationFilter_PhoneSheet_BuildsTheQuery",
        "Tests",
        [],
        [new TestCaseLink("112", "testiny")]);

    public static RecordingReviewRequest Page(RecordingMedium medium = RecordingMedium.Page)
    {
        return new RecordingReviewRequest(
            Test,
            medium,
            Case,
            [new ReviewedEvent(false, "open acme/billing/default/annotations", true), new ReviewedEvent(true, "the user menu is visible", true)],
            [
                new ReviewedStep(
                    1,
                    "Click \"Filters\"",
                    "Passed",
                    [
                        new ReviewedEvent(false, "click button \"Filters\"", true),
                        new ReviewedEvent(true, "dialog \"Filters\" is visible", true, Because: "the sheet opens"),
                    ]),
                new ReviewedStep(2, "Pick the type", "Passed", [new ReviewedEvent(false, "click option \"Subject\"", true)]),
                new ReviewedStep(null, "Clean up", "Passed", []),
            ]);
    }
}

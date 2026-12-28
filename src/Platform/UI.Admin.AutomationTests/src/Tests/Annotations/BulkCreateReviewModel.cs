namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationBulkCreateTests.BulkCreate_ReviewProblems_BlockUntilRemoved in AnnotationBulkCreateTests.json: how
// many keys the first list has, one over the limit (the test numbers them after Created), a key that exists before, a new
// key, which the second list has twice, and the invalid lines of the second list, one for each problem that the test
// expects and in the order of those problems.
public sealed record BulkCreateReviewModel(int TooManyKeys, string Existing, string Created, string[] Invalid);

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationDetailTests.AnnotationDetail_OldTabUrls_Redirect in AnnotationDetailTests.json: the key in the old
// URLs, which need not exist, the filter (q) in the old URL of the effective configuration, and the version (v) in that of
// the versions, a text as the URL has it.
public sealed record AnnotationOldUrlModel(string Key, string Filter, string Version);

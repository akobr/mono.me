namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFilterTests.AnnotationFilter_Qualifiers_NarrowTheCatalog in AnnotationFilterTests.json: a unit of
// execution and a second execution of the same subject and responsibility, each with a context of its own, and the terms of
// the filters that narrow the catalog to some of them.
public sealed record AnnotationQualifiersModel(string UnitOfExecution, string Execution, AnnotationFilterTerms Terms);

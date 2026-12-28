namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFilterTests.AnnotationFilter_InvalidTerms_WarnAndAreIgnored in AnnotationFilterTests.json: four
// terms that filter nothing, with an unknown type, status or attribute, or a type without a value, and one with an unknown
// qualifier, which searches its text.
public sealed record InvalidFilterTermsModel(
    string UnknownType,
    string UnknownStatus,
    string UnknownAttribute,
    string WithoutValue,
    string UnknownQualifier);

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFormTests.AnnotationForm_UnitFields_TypeDefinitionAndCronHint in AnnotationFormTests.json: the unit,
// the type it gets, by the type's name in "Unit type" (the checks name the help texts of Time), a Cron expression with too
// few fields, which gets a hint, and the one that is saved.
public sealed record UnitDefinitionModel(string Unit, string UnitType, string ShortDefinition, string Definition);

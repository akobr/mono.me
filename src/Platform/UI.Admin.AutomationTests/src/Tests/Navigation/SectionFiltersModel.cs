namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationRoutingTests.PageMemory_ReturnToSection_RestoresItsFilter in NavigationRoutingTests.json: the
// filters typed on the annotations and on the configurations. They match nothing, and they differ, or the test could not
// tell the memories of the two sections apart.
public sealed record SectionFiltersModel(string AnnotationsFilter, string ConfigurationsFilter)
{
    public string ConfigurationsFilter { get; } = ModelValue.Require(
        ConfigurationsFilter,
        ConfigurationsFilter != AnnotationsFilter,
        "must differ from annotationsFilter");
}

using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingCompareTests.CompareViews_OtherView_PreselectedAndDiffed in ModelingCompareTests.json: the name
// of the second view, <v>; the responsibility that exists in both views; and its own configuration in the default view
// and in the other one. They differ in the value of atCompare only, so their comparison has one changed line.
public sealed record ViewComparisonModel(string OtherView, string Annotation, JsonObject Configuration, JsonObject OtherConfiguration);

using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationCreateTests.Configurations_StartFromTemplate_CopiesTypeTemplate in ConfigurationCreateTests.json:
// the disposable project, the template of its type Responsibility, the responsibility whose configuration starts from the
// template (A of the case) and the one whose own configuration stays empty (B).
public sealed record TypeTemplateModel(string Project, JsonObject Template, string FromTemplate, string Empty);

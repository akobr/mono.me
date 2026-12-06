using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Tests.Views;

// List and Create: sform story views lists the views of a project ("default" and the registered ones) and creates
// (registers) one with a description; the Administrator operations refuse a Reader.
[Area(Area.Views)]
public sealed class ViewListTests : CliTest
{
    // VIW-LST-01: story views create registers a view with its description, and story views list shows it next to
    // default; a registered or reserved name fails with 2.
    // In a disposable project: sform story views list -p <p> prints "# Views of <p>" and the row of default, marked as the
    // default. story views create <v1> -d "<text1>" prints "Created the view '<v1>' in '<p>'." and "Work in it with -v
    // <v1>, or make it your default with 'sform account set -p <p> -v <v1>'.", and --description "<text2>" creates <v2>;
    // the list then has default, <v1> with <text1> and <v2> with <text2>, both registered. Creating <v1> again ends with 2,
    // "The view '<v1>' is already registered in '<p>'." and "Error code: ViewExists"; creating views ends with 2, "The view
    // name 'views' is reserved." and "Error code: InvalidName".
    [Test]
    [TestCase(529)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    [Covers("story views list")]
    [Covers("story views create", "arg0", "-d", "--description")]
    public async Task ViewsCreate_RegistersView()
    {
        var project = await CreateDisposableProjectAsync();
        var first = CliData.ViewName();
        var second = CliData.ViewName();
        var firstText = $"{CliData.RunSlug} {CliData.Value()}";
        var secondText = $"{CliData.RunSlug} {CliData.Value()}";

        await Step(1, "Run sform story views list");
        var empty = (await Sform(ViewOutput.Command(project, "list")))
            .ShouldSucceed()
            .ShouldHaveLine(ViewOutput.ListHeader(project));
        Verify("the list has the row of default, marked as the default", () =>
        {
            if (empty.TableRow("default") is not { } row || !row.Contains("yes"))
            {
                throw empty.Fail("listed no row \"default yes …\"");
            }
        });

        await Step(2, "Run sform story views create -d");
        (await Sform(ViewOutput.Command(project, "create", first, "-d", firstText)))
            .ShouldSucceed()
            .ShouldContain($"Created the view '{first}' in '{project}'.")
            .ShouldContain($"Work in it with -v {first}, or make it your default with 'sform account set -p {project} -v {first}'.");

        await Step(3, "Run sform story views create --description");
        (await Sform(ViewOutput.Command(project, "create", second, "--description", secondText)))
            .ShouldSucceed()
            .ShouldContain($"Created the view '{second}' in '{project}'.");

        await Step(4, "Run sform story views list again");
        var listed = (await Sform(ViewOutput.Command(project, "list"))).ShouldSucceed();
        await Assert.That(listed.TableRow("default")).IsNotNull();
        foreach (var (view, text) in new[] { (first, firstText), (second, secondText) })
        {
            var row = ViewOutput.RowLineOf(listed, view) ?? throw listed.Fail($"listed no row of the view {view}");
            Verify($"the view {view} is registered with its description", () =>
            {
                if (!row.Contains(text, StringComparison.Ordinal) || !listed.TableRow(view)!.Contains("yes"))
                {
                    throw listed.Fail($"listed the view {view} as \"{row}\", not registered with \"{text}\"");
                }
            });
        }

        await Step(5, "Run sform story views create with a registered name");
        (await Sform(ViewOutput.Command(project, "create", first)))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain($"The view '{first}' is already registered in '{project}'.")
            .ShouldContain("Error code: ViewExists");

        await Step(6, "Run sform story views create views");
        (await Sform(ViewOutput.Command(project, "create", "views")))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("The view name 'views' is reserved.")
            .ShouldContain("Error code: InvalidName");
    }

    // VIW-LST-02: A Reader lists the views and is refused --include-deleted, create, delete and restore with 44.
    // As exactly a Reader (of <reader project> of Target:RoleProjects, or of the target project): sform story views list -p
    // <p> prints "# Views of <p>" and the row of default with 0; story views list --include-deleted, story views create
    // <view>, story views delete <view2> -y and story views restore <view2> each end with 44, "No Administrator access to
    // '<p>'." and "Error code: AccessDenied", before any question, and create nothing.
    [Test]
    [TestCase(530)]
    [UserRole(Role.Reader)]
    [Covers("story views list", "--include-deleted")]
    [Covers("story views create")]
    [Covers("story views delete")]
    [Covers("story views restore")]
    public async Task Views_Reader_ListsAndIsRefused()
    {
        var view = CliData.ViewName();
        var other = CliData.ViewName();
        var refusal = $"No Administrator access to '{ProjectKey}'.";

        await Step(1, "Run sform story views list as a Reader");
        var list = (await Sform(ViewOutput.Command(ProjectKey, "list")))
            .ShouldSucceed()
            .ShouldHaveLine(ViewOutput.ListHeader(ProjectKey));
        await Assert.That(list.TableRow("default")).IsNotNull();

        await Step(2, "Run sform story views list --include-deleted as a Reader");
        ShouldBeRefused(await Sform(ViewOutput.Command(ProjectKey, "list", "--include-deleted")), refusal);

        await Step(3, "Run sform story views create as a Reader");
        ShouldBeRefused(await Sform(ViewOutput.Command(ProjectKey, "create", view)), refusal)
            .ShouldNotContain("Created the view");

        await Step(4, "Run sform story views delete -y as a Reader");
        ShouldBeRefused(await Sform(ViewOutput.Command(ProjectKey, "delete", other, "-y")), refusal)
            .ShouldNotContain("cannot ask", SformStream.StdErr)
            .ShouldNotContain("Deleted the view");

        await Step(5, "Run sform story views restore as a Reader");
        ShouldBeRefused(await Sform(ViewOutput.Command(ProjectKey, "restore", other)), refusal)
            .ShouldNotContain("Restored the view");

        var after = (await Sform(ViewOutput.Command(ProjectKey, "list"))).ShouldSucceed();
        await Assert.That(after.TableRow(view)).IsNull();
    }

    private static SformResult ShouldBeRefused(SformResult result, string refusal)
    {
        return result
            .ShouldExitWith(CliExit.Unauthorized)
            .ShouldContain(refusal)
            .ShouldContain("Error code: AccessDenied");
    }
}

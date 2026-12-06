using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Tests.Views;

// Context: the view commands are context commands (-p|--projectKey, -v|--view of BaseContextCommand); the project is the
// one of --projectKey, the view the argument of create, delete and restore, which -v and --view may only repeat, and list
// does not use -v.
[Area(Area.Views)]
public sealed class ViewContextTests : CliTest
{
    // VIW-CTX-01: The view commands act on the project of --projectKey; -v and --view may only name the view of the
    // argument, and list does not use them.
    // After a fresh sign-in, in a disposable project <p>: sform story views create <v> --projectKey <p> -v <v> prints
    // "Created the view '<v>' in '<p>'."; create <v2> --projectKey <p> --view <other> ends with 2 before any call, "-v names
    // the view '<other>' and the argument '<v2>'; name the view once, as the argument.". list --projectKey <p> with -v
    // <other> and with --view <other> prints "# Views of <p>" with default and <v>, without <v2>. delete <v> --projectKey
    // <p> -v <other> -y and restore <v> --projectKey <p> --view <other> end with 2 and the same sentence for <v>, which
    // stays listed; delete <v> --projectKey <p> --view <v> -y prints "Deleted the view '<v>' of '<p>'." and restore <v>
    // --projectKey <p> -v <v> "Restored the view '<v>' of '<p>'.".
    [Test]
    [TestCase(534)]
    [UserRole(Role.Owner)]
    [FreshSignIn]
    [DisposableProject]
    [Covers("story views list", "--projectKey", "-v", "--view")]
    [Covers("story views create", "--projectKey", "-v", "--view")]
    [Covers("story views delete", "--projectKey", "-v", "--view")]
    [Covers("story views restore", "--projectKey", "-v", "--view")]
    public async Task Views_ContextOptions_TargetProject()
    {
        await SignInRecentlyAsync();
        var project = await CreateDisposableProjectAsync();
        var view = CliData.ViewName();
        var second = CliData.ViewName();
        var other = CliData.ViewName();

        await Step(1, "Run sform story views create --projectKey with -v naming the view");
        (await Sform("story", "views", "create", view, "--projectKey", project, "-v", view))
            .ShouldSucceed()
            .ShouldContain($"Created the view '{view}' in '{project}'.");

        await Step(2, "Run sform story views create --projectKey with --view naming another view");
        (await Sform("story", "views", "create", second, "--projectKey", project, "--view", other))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain(Mismatch(other, second))
            .ShouldNotContain("Created the view");

        await Step(3, "Run sform story views list --projectKey with -v and with --view");
        foreach (var option in new[] { "-v", "--view" })
        {
            var list = (await Sform("story", "views", "list", "--projectKey", project, option, other))
                .ShouldSucceed()
                .ShouldHaveLine(ViewOutput.ListHeader(project));
            await Assert.That(list.TableRow("default")).IsNotNull();
            await Assert.That(list.TableRow(view)).IsNotNull();
            await Assert.That(list.TableRow(second)).IsNull();
        }

        await Step(4, "Run sform story views delete and restore with -v and --view naming another view");
        (await Sform("story", "views", "delete", view, "--projectKey", project, "-v", other, "-y"))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain(Mismatch(other, view))
            .ShouldNotContain("Deleted the view");
        (await Sform("story", "views", "restore", view, "--projectKey", project, "--view", other))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain(Mismatch(other, view))
            .ShouldNotContain("Restored the view");
        var kept = (await Sform(ViewOutput.Command(project, "list"))).ShouldSucceed();
        await Assert.That(kept.TableRow(view)).IsNotNull();

        await Step(5, "Run sform story views delete --projectKey with --view naming the view");
        (await Sform("story", "views", "delete", view, "--projectKey", project, "--view", view, "-y"))
            .ShouldSucceed()
            .ShouldContain($"Deleted the view '{view}' of '{project}'.");

        await Step(6, "Run sform story views restore --projectKey with -v naming the view");
        (await Sform("story", "views", "restore", view, "--projectKey", project, "-v", view))
            .ShouldSucceed()
            .ShouldContain($"Restored the view '{view}' of '{project}'.");
    }

    // What create, delete and restore print for a -v or --view that names another view than the argument.
    private static string Mismatch(string option, string argument)
    {
        return $"-v names the view '{option}' and the argument '{argument}'; name the view once, as the argument.";
    }
}

using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Tests.Views;

// Delete and Restore: sform story views delete and restore of a view (spec 424-390, 18). A delete and a restore need a
// sign-in within the API's step-up window, so the cases that change a view sign in fresh ([FreshSignIn]) and act in a
// disposable project, which their cleanup purges with its views. A purge starts no earlier than two minutes after its
// delete, so --wait runs with --timeout 15 and a run of 16 minutes.
[Area(Area.Views)]
public sealed class ViewDeletionTests : CliTest
{
    // --timeout of --wait (minutes), and the options of such a run of sform, which may take a minute longer.
    private const string WaitMinutes = "15";

    private static SformRunOptions UntilPurged => new() { Timeout = TimeSpan.FromMinutes(16), Label = "until the purge ends" };

    // VIW-DEL-01: story views delete in a terminal shows what the delete removes and deletes the view after the typed
    // name; the view's data is refused, list --include-deleted shows it, and restore brings it back.
    // After a fresh sign-in, in a disposable project with <rst> in a view <v> registered with a description: sform story
    // views delete <v> -p <p> in a pseudo terminal prints "# Delete the view '<v>' of '<p>'" and "It removes:" with the
    // counts of Annotations (1 at least), Configurations, Public pairs and Secrets, and asks "Type the view's name '<v>' to
    // delete the view '<v>' of '<p>'"; a wrong name prints "Aborted, nothing was deleted." with 40 and <rst> is still read.
    // Typing <v> prints "Deleted the view '<v>' of '<p>'." and the restore hint ('sform story views restore <v> -p <p>').
    // story views list has no row of <v>, --include-deleted has it and the restore hint; story get <rst> -v <v> and story
    // views create <v> end with 2, "The view '<v>' of the project '<p>' was deleted on …", "Error code: ViewDeleted" and
    // "An Administrator of the project can restore it with 'sform story views restore <v> -p <p>' until …". story views
    // restore <v> prints "Restored the view '<v>' of '<p>'."; <rst> is read again and <v> listed, registered, with its
    // description.
    [Test]
    [TestCase(531)]
    [UserRole(Role.Owner)]
    [FreshSignIn]
    [Terminal]
    [DisposableProject]
    [Covers("story views delete", "arg0")]
    [Covers("story views list", "--include-deleted")]
    [Covers("story views restore", "arg0")]
    public async Task ViewsDelete_TypedName_DeletesAndRestores()
    {
        await SignInRecentlyAsync();
        var project = await CreateDisposableProjectAsync();
        var view = CliData.ViewName();
        var text = $"{CliData.RunSlug} {CliData.Value()}";
        var key = CliData.ResponsibilityKey();
        (await Sform("story", "set", key, "-p", project, "-v", view)).ShouldSucceed();
        (await Sform(ViewOutput.Command(project, "create", view, "-d", text))).ShouldSucceed();
        var subject = $"the view '{view}' of '{project}'";

        await Step(1, "Run sform story views delete in a terminal, typing a wrong name");
        await using (var wrong = await StartSformInTerminal(ViewOutput.Command(project, "delete", view)))
        {
            await wrong.ExpectAsync($"Delete {subject}");
            await wrong.ExpectAsync("It removes:");
            foreach (var label in ViewOutput.PreviewCounts)
            {
                await wrong.ExpectAsync(label);
            }

            await wrong.ExpectAsync($"Type the view's name '{view}' to delete {subject}");
            await wrong.SendLineAsync("not-the-view");
            var aborted = (await wrong.WaitForExitAsync())
                .ShouldExitWith(CliExit.Aborted)
                .ShouldContain("Aborted, nothing was deleted.");
            Verify("the preview counts the annotation of the view", () =>
            {
                if (aborted.CountAfter("Annotations") is not ({ } count and >= 1))
                {
                    throw aborted.Fail("counted no annotation of the view (\"Annotations  <n>\" with n of 1 at least)");
                }
            });
        }

        (await Sform("story", "get", key, "-p", project, "-v", view)).ShouldSucceed();

        await Step(2, "Run sform story views delete in a terminal, typing the name");
        await using (var typed = await StartSformInTerminal(ViewOutput.Command(project, "delete", view)))
        {
            await typed.ExpectAsync($"Type the view's name '{view}' to delete {subject}");
            await typed.SendLineAsync(view);
            (await typed.WaitForExitAsync())
                .ShouldSucceed()
                .ShouldContain($"Deleted the view '{view}' of '{project}'.")
                .ShouldContain("It is purged after ")
                .ShouldContain($"until then restore it with 'sform story views restore {view} -p {project}'.");
        }

        await Step(3, "Run sform story views list without and with --include-deleted");
        var active = (await Sform(ViewOutput.Command(project, "list"))).ShouldSucceed();
        await Assert.That(active.TableRow(view)).IsNull();
        var all = (await Sform(ViewOutput.Command(project, "list", "--include-deleted")))
            .ShouldSucceed()
            .ShouldContain("Restore a deleted view with 'sform story views restore <view>' until its purge starts.");
        await Assert.That(all.TableRow(view)).IsNotNull();

        await Step(4, "Run sform story get in the deleted view, and sform story views create with its name");
        var restoreHint = $"An Administrator of the project can restore it with 'sform story views restore {view} -p {project}' until ";
        (await Sform("story", "get", key, "-p", project, "-v", view))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain($"The view '{view}' of the project '{project}' was deleted on ")
            .ShouldContain("Error code: ViewDeleted")
            .ShouldContain(restoreHint);
        (await Sform(ViewOutput.Command(project, "create", view)))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain($"The view '{view}' of the project '{project}' was deleted on ")
            .ShouldContain("Error code: ViewDeleted")
            .ShouldContain(restoreHint);

        await Step(5, "Run sform story views restore, then read the view");
        (await Sform(ViewOutput.Command(project, "restore", view)))
            .ShouldSucceed()
            .ShouldContain($"Restored the view '{view}' of '{project}'.");
        (await Sform("story", "get", key, "-p", project, "-v", view)).ShouldSucceed();
        var restored = (await Sform(ViewOutput.Command(project, "list"))).ShouldSucceed();
        var row = ViewOutput.RowLineOf(restored, view) ?? throw restored.Fail($"listed no row of the view {view}");
        Verify($"the view {view} is registered again with its description", () =>
        {
            if (!row.Contains(text, StringComparison.Ordinal) || !restored.TableRow(view)!.Contains("yes"))
            {
                throw restored.Fail($"listed the view {view} as \"{row}\", not registered with \"{text}\"");
            }
        });
    }

    // VIW-DEL-02: story views delete -y --purge-now --wait purges the view and sets a default view of it back to default;
    // --yes deletes without asking.
    // After a fresh sign-in, in a disposable project <p> with <rst> in the views <v1> and <v2>, and the default project <p>
    // with the view <v1>: sform story views delete <v1> -p <p> -y --purge-now --wait --timeout 15 asks nothing and prints
    // "Deleted the view '<v1>' of '<p>'.", "'<v1>' was the default view of your default project '<p>', so sform set it back
    // to 'default'.", "The purge of the view '<v1>' of '<p>' starts within a few minutes; …" and "The view '<v1>' of '<p>'
    // is purged." with 0; sform.settings.json then names <p> with the view default. story views list --include-deleted has
    // no row of <v1>, and story get <rst> -v <v1> ends with 2 and "The annotation '<rst>' has not been found.". story views
    // delete <v2> --yes deletes it without a question, and --include-deleted lists it.
    [Test]
    [TestCase(532)]
    [UserRole(Role.Owner)]
    [FreshSignIn]
    [DisposableProject]
    [Covers("story views delete", "arg0", "-y", "--yes", "--purge-now", "--wait", "--timeout")]
    public async Task ViewsDelete_PurgeNowWait_Purges()
    {
        await SignInRecentlyAsync();
        var project = await CreateDisposableProjectAsync();
        var first = CliData.ViewName();
        var second = CliData.ViewName();
        var key = CliData.ResponsibilityKey();
        (await Sform("story", "set", key, "-p", project, "-v", first)).ShouldSucceed();
        (await Sform("story", "set", key, "-p", project, "-v", second)).ShouldSucceed();
        (await Sform("account", "set", "-p", project, "-v", first)).ShouldSucceed();

        await Step(1, "Run sform story views delete -y --purge-now --wait --timeout 15");
        (await Sform(UntilPurged, ViewOutput.Command(project, "delete", first, "-y", "--purge-now", "--wait", "--timeout", WaitMinutes)))
            .ShouldSucceed()
            .ShouldNotContain("cannot ask", SformStream.StdErr)
            .ShouldContain($"Deleted the view '{first}' of '{project}'.")
            .ShouldContain($"'{first}' was the default view of your default project '{project}', so sform set it back to 'default'.")
            .ShouldContain($"The purge of the view '{first}' of '{project}' starts within a few minutes; once it starts, it can no longer be restored.")
            .ShouldContain($"The view '{first}' of '{project}' is purged");
        await Assert.That(Home.AccessSetting("projectName")).IsEqualTo(project[(project.IndexOf('.', StringComparison.Ordinal) + 1)..]);
        await Assert.That(Home.AccessSetting("viewName")).IsEqualTo("default");

        await Step(2, "Run sform story views list --include-deleted and sform story get in the purged view");
        var listed = (await Sform(ViewOutput.Command(project, "list", "--include-deleted"))).ShouldSucceed();
        await Assert.That(listed.TableRow(first)).IsNull();
        (await Sform("story", "get", key, "-p", project, "-v", first))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain($"The annotation '{key}' has not been found.");

        await EnsureRecentSignInAsync();
        await Step(3, "Run sform story views delete --yes, then sform story views list --include-deleted");
        (await Sform(ViewOutput.Command(project, "delete", second, "--yes")))
            .ShouldSucceed()
            .ShouldNotContain("cannot ask", SformStream.StdErr)
            .ShouldContain($"Deleted the view '{second}' of '{project}'.");
        var deleted = (await Sform(ViewOutput.Command(project, "list", "--include-deleted"))).ShouldSucceed();
        await Assert.That(deleted.TableRow(second)).IsNotNull();
    }

    // VIW-DEL-03: The view default is never deleted or restored, an unknown view fails with 2, and without a terminal the
    // delete ends with 43.
    // As an Administrator of the target project, with <rst> in a generated view <v>: sform story views delete default -y
    // ends with 2 and "The view 'default' belongs to every project and is never deleted.", story views restore default
    // with 2 and "The view 'default' is never deleted, so there is nothing to restore.", both before any call; story views
    // delete <generated> -y ends with 2 and "The view '<generated>' of the project '<p>' doesn't exist."; story views
    // delete <v> on redirected input prints "# Delete the view '<v>' of '<p>'" and ends with 43 ("! sform cannot ask for
    // the confirmation of the delete: the input is redirected." and "Pass -y|--yes to delete without asking."), and <rst>
    // is still read in <v>.
    [Test]
    [TestCase(533)]
    [UserRole(Role.Admin)]
    [Covers("story views delete", "arg0", "-y")]
    [Covers("story views restore", "arg0")]
    public async Task ViewsDelete_DefaultUnknownOrRedirected_Refused()
    {
        var view = CliData.ViewName();
        var unknown = CliData.ViewName();
        var key = CliData.ResponsibilityKey();
        (await Sform("story", "set", key, "-p", ProjectKey, "-v", view)).ShouldSucceed();

        await Step(1, "Run sform story views delete default -y");
        (await Sform(ViewOutput.Command(ProjectKey, "delete", "default", "-y")))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("The view 'default' belongs to every project and is never deleted.")
            .ShouldNotContain("# Delete the view");

        await Step(2, "Run sform story views restore default");
        (await Sform(ViewOutput.Command(ProjectKey, "restore", "default")))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("The view 'default' is never deleted, so there is nothing to restore.");

        await Step(3, "Run sform story views delete -y with a view that does not exist");
        (await Sform(ViewOutput.Command(ProjectKey, "delete", unknown, "-y")))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain($"The view '{unknown}' of the project '{ProjectKey}' doesn't exist.")
            .ShouldNotContain("Deleted the view");

        await Step(4, "Run sform story views delete with the input redirected");
        (await Sform(new SformRunOptions { Label = "input redirected" }, ViewOutput.Command(ProjectKey, "delete", view)))
            .ShouldExitWith(CliExit.InteractionNeeded)
            .ShouldHaveLine($"# Delete the view '{view}' of '{ProjectKey}'")
            .ShouldContain("! sform cannot ask for the confirmation of the delete: the input is redirected.", SformStream.StdErr)
            .ShouldContain("Pass -y|--yes to delete without asking.", SformStream.StdErr);
        (await Sform("story", "get", key, "-p", ProjectKey, "-v", view)).ShouldSucceed();
    }
}

using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using _42.Testing.UI.Automation.Runtime.Users;

namespace _42.Platform.Cli.AutomationTests.Tests.Account;

// Deletion: sform account points delete, deleted, restore and purge of a disposable project or organization of the test's
// own (spec 424-390, 18). A delete, a restore and a purge need a sign-in within the API's step-up window, so each case
// signs in fresh ([FreshSignIn]: an empty home of the test, signed in at its start). A purge starts no earlier than two
// minutes after its delete and runs in the background, so --wait runs with --timeout 15 and a run of 16 minutes. What a
// case leaves deleted, the cleanup of CreateDisposableProjectAsync or CreateDisposableOrganizationAsync purges.
[Area(Area.Account)]
public sealed class AccessPointDeletionTests : CliTest
{
    // --timeout of --wait (minutes), and the options of such a run of sform, which may take a minute longer.
    private const string WaitMinutes = "15";

    // A second pool user who is no Owner of Target:Organization: an Owner of the organization may delete every project in
    // it, whatever its role in the project.
    private static readonly UserRequirement NoOwner = UserRequirement.Any.Except(PlatformRoles.Owner);

    private static SformRunOptions UntilPurged => new() { Timeout = TimeSpan.FromMinutes(16), Label = "until the purge ends" };

    // ACC-DEL-01: points delete in a terminal shows what the delete removes and deletes the project after the typed key;
    // the project is then refused, and points deleted lists it.
    // After a fresh sign-in, in a disposable project: sform account points delete <p> in a pseudo terminal prints "#
    // Delete the project '<p>'", "It removes:" with the counts of Views, Annotations, Configurations, Public pairs, Secrets,
    // Machines, Members and Pending invitations, and asks "Type the key '<p>' to delete the project '<p>'"; a wrong key
    // prints "Aborted, nothing was deleted." with 40, and account points still lists <p>. Typing <p> prints "Deleted the
    // project '<p>'." and "It is purged after <time>; until then restore it with 'sform account points restore <p>'." with
    // 0. Then account points no longer lists it; sform story -p <p> ends with 2, "The project '<p>' was deleted on …",
    // "Error code: ProjectDeleted" and "An Owner can restore it with 'sform account points restore <p>' until …"; account
    // points deleted prints "# Deleted organizations and projects" and the row of <p>: project, pending, restorable yes.
    [Test]
    [TestCase(523)]
    [UserRole(Role.Owner)]
    [FreshSignIn]
    [Terminal]
    [DisposableProject]
    [Covers("account points delete", "arg0")]
    [Covers("account points deleted")]
    public async Task PointsDelete_TypedKey_DeletesProject()
    {
        await SignInRecentlyAsync();
        var project = await CreateDisposableProjectAsync();

        await Step(1, "Run sform account points delete in a terminal, typing a wrong key");
        await using (var wrong = await StartSformInTerminal("account", "points", "delete", project))
        {
            await ExpectPointPreviewAsync(wrong, $"Delete the project '{project}'");
            await wrong.ExpectAsync($"Type the key '{project}' to delete the project '{project}'");
            await wrong.SendLineAsync("not-the-key");
            (await wrong.WaitForExitAsync())
                .ShouldExitWith(CliExit.Aborted)
                .ShouldContain("Aborted, nothing was deleted.");
        }

        await Assert.That(await RoleInAccessPointsAsync(project)).IsEqualTo(PlatformRoles.Owner);

        await Step(2, "Run sform account points delete in a terminal, typing the key");
        await using (var typed = await StartSformInTerminal("account", "points", "delete", project))
        {
            await typed.ExpectAsync($"Type the key '{project}' to delete the project '{project}'");
            await typed.SendLineAsync(project);
            (await typed.WaitForExitAsync())
                .ShouldSucceed()
                .ShouldContain($"Deleted the project '{project}'.")
                .ShouldContain("It is purged after ")
                .ShouldContain($"until then restore it with 'sform account points restore {project}'.");
        }

        await Step(3, "Run sform account points");
        await Assert.That(await RoleInAccessPointsAsync(project)).IsNull();

        await Step(4, "Run sform story -p with the deleted project");
        (await Sform(InProject("story")))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain($"The project '{project}' was deleted on ")
            .ShouldContain("Error code: ProjectDeleted")
            .ShouldContain($"An Owner can restore it with 'sform account points restore {project}' until ");

        await Step(5, "Run sform account points deleted");
        var deleted = (await Sform("account", "points", "deleted")).ShouldSucceed().ShouldHaveLine(DeletionOutput.DeletedHeader);
        Verify($"account points deleted lists {project} as a pending, restorable project", () =>
        {
            if (!DeletionOutput.IsPendingAndRestorable(deleted.TableRow(project), "project"))
            {
                throw deleted.Fail($"listed no row \"{project} project … pending … yes\"");
            }
        });
    }

    // ACC-DEL-02: Without a terminal points delete ends with 43; -y deletes without asking and clears the default project,
    // and points restore brings the project back with its data.
    // After a fresh sign-in, in a disposable project with <rst>: sform account points delete <p> with the input redirected
    // prints the preview and ends with 43 ("! sform cannot ask for the confirmation of the delete: the input is
    // redirected." and "Pass -y|--yes to delete without asking." on stderr), and <rst> is still read. With the default
    // project set to <p>, account points delete <p> -y asks nothing and prints "Deleted the project '<p>'.", the restore
    // hint and "'<p>' was your default project, so sform cleared it; choose another with 'sform account set'.", and
    // sform.settings.json names no default project. account points restore <p> prints "Restored the project '<p>'.";
    // <rst> is read again, account points lists "- <p> [Owner]" and account points deleted no row of it. account points
    // delete <p> --yes deletes it again without a question.
    [Test]
    [TestCase(524)]
    [UserRole(Role.Owner)]
    [FreshSignIn]
    [DisposableProject]
    [Covers("account points delete", "arg0", "-y", "--yes")]
    [Covers("account points restore", "arg0")]
    public async Task PointsDeleteRestore_BringsProjectBack()
    {
        await SignInRecentlyAsync();
        var project = await CreateDisposableProjectAsync();
        var key = CliData.ResponsibilityKey();
        (await Sform(InProject("story", "set", key))).ShouldSucceed();

        await Step(1, "Run sform account points delete with the input redirected");
        (await Sform(new SformRunOptions { Label = "input redirected" }, "account", "points", "delete", project))
            .ShouldExitWith(CliExit.InteractionNeeded)
            .ShouldHaveLine($"# Delete the project '{project}'")
            .ShouldContain("! sform cannot ask for the confirmation of the delete: the input is redirected.", SformStream.StdErr)
            .ShouldContain("Pass -y|--yes to delete without asking.", SformStream.StdErr);
        (await Sform(InProject("story", "get", key))).ShouldSucceed();

        await Step(2, "Set the project as the default, then run sform account points delete -y");
        (await Sform("account", "set", "-p", project)).ShouldSucceed();
        (await Sform("account", "points", "delete", project, "-y"))
            .ShouldSucceed()
            .ShouldNotContain("cannot ask", SformStream.StdErr)
            .ShouldContain($"Deleted the project '{project}'.")
            .ShouldContain($"until then restore it with 'sform account points restore {project}'.")
            .ShouldContain($"'{project}' was your default project, so sform cleared it; choose another with 'sform account set'.");
        Verify("sform.settings.json names no default project", () =>
        {
            if (Home.HasDefaultProject)
            {
                throw new InvalidOperationException($"sform.settings.json still names the default project {Home.AccessSetting("organizationName")}.{Home.AccessSetting("projectName")}.");
            }
        });

        await Step(3, "Run sform account points restore");
        (await Sform("account", "points", "restore", project))
            .ShouldSucceed()
            .ShouldContain($"Restored the project '{project}'.");

        await Step(4, "Read the annotation, sform account points and sform account points deleted");
        (await Sform(InProject("story", "get", key))).ShouldSucceed();
        await Assert.That(await RoleInAccessPointsAsync(project)).IsEqualTo(PlatformRoles.Owner);
        var deleted = (await Sform("account", "points", "deleted")).ShouldSucceed();
        await Assert.That(deleted.TableRow(project)).IsNull();

        await Step(5, "Run sform account points delete --yes");
        (await Sform("account", "points", "delete", project, "--yes"))
            .ShouldSucceed()
            .ShouldNotContain("cannot ask", SformStream.StdErr)
            .ShouldContain($"Deleted the project '{project}'.");
    }

    // ACC-DEL-03: points delete --purge-now --wait purges the project, which can then no longer be restored.
    // After a fresh sign-in, in a disposable project with <rst>: sform account points delete <p> -y --purge-now --wait
    // --timeout 15 prints "Deleted the project '<p>'.", "The purge of the project '<p>' starts within a few minutes; once it
    // starts, it can no longer be restored." and "Waiting for the purge of the project '<p>'…", then "The project '<p>' is
    // purged." with 0 within 15 minutes. account points and account points deleted list no <p>, and account points restore
    // <p> ends with 2 and "The project '<p>' doesn't exist."
    [Test]
    [TestCase(525)]
    [UserRole(Role.Owner)]
    [FreshSignIn]
    [DisposableProject]
    [Covers("account points delete", "-y", "--purge-now", "--wait", "--timeout")]
    [Covers("account points restore")]
    public async Task PointsDelete_PurgeNowWait_Purges()
    {
        await SignInRecentlyAsync();
        var project = await CreateDisposableProjectAsync();
        (await Sform(InProject("story", "set", CliData.ResponsibilityKey()))).ShouldSucceed();

        await Step(1, "Run sform account points delete -y --purge-now --wait --timeout 15");
        (await Sform(UntilPurged, "account", "points", "delete", project, "-y", "--purge-now", "--wait", "--timeout", WaitMinutes))
            .ShouldSucceed()
            .ShouldContain($"Deleted the project '{project}'.")
            .ShouldContain($"The purge of the project '{project}' starts within a few minutes; once it starts, it can no longer be restored.")
            .ShouldContain($"Waiting for the purge of the project '{project}'")
            .ShouldContain($"The project '{project}' is purged");

        await Step(2, "Run sform account points and sform account points deleted");
        await Assert.That(await RoleInAccessPointsAsync(project)).IsNull();
        var deleted = (await Sform("account", "points", "deleted")).ShouldSucceed();
        await Assert.That(deleted.TableRow(project)).IsNull();

        await EnsureRecentSignInAsync();
        await Step(3, "Run sform account points restore with the purged project");
        (await Sform("account", "points", "restore", project))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain($"The project '{project}' doesn't exist.")
            .ShouldNotContain("Restored the project");
    }

    // ACC-DEL-04: points purge asks for the key, ends with 43 without a terminal, purges with --yes --wait, and ends with 42
    // for a purged project.
    // After a fresh sign-in, a disposable project deleted with account points delete <p> -y: account points purge <p> with
    // the input redirected prints "The project '<p>' was deleted on … by …." and ends with 43 ("! sform cannot ask for the
    // confirmation of the purge: the input is redirected." and "Pass -y|--yes to purge without asking."); in a pseudo
    // terminal it asks "Type the key '<p>' to purge the project '<p>' now", and a wrong key prints "Aborted, nothing was
    // purged." with 40 while account points deleted still shows <p> restorable. account points purge <p> --yes --wait
    // --timeout 15 prints "The purge of the project '<p>' starts within a few minutes; …" and "The project '<p>' is purged."
    // with 0; account points purge <p> -y then ends with 42 and "The project '<p>' is purged already."
    [Test]
    [TestCase(526)]
    [UserRole(Role.Owner)]
    [FreshSignIn]
    [Terminal]
    [DisposableProject]
    [Covers("account points purge", "arg0", "-y", "--yes", "--wait", "--timeout")]
    public async Task PointsPurge_TypedKeyOrYes_Purges()
    {
        await SignInRecentlyAsync();
        var project = await CreateDisposableProjectAsync();
        (await Sform("account", "points", "delete", project, "-y")).ShouldSucceed();

        await Step(1, "Run sform account points purge with the input redirected");
        (await Sform(new SformRunOptions { Label = "input redirected" }, "account", "points", "purge", project))
            .ShouldExitWith(CliExit.InteractionNeeded)
            .ShouldContain($"The project '{project}' was deleted on ")
            .ShouldContain("! sform cannot ask for the confirmation of the purge: the input is redirected.", SformStream.StdErr)
            .ShouldContain("Pass -y|--yes to purge without asking.", SformStream.StdErr);

        await Step(2, "Run sform account points purge in a terminal, typing a wrong key");
        await using (var wrong = await StartSformInTerminal("account", "points", "purge", project))
        {
            await wrong.ExpectAsync($"Type the key '{project}' to purge the project '{project}' now");
            await wrong.SendLineAsync("not-the-key");
            (await wrong.WaitForExitAsync())
                .ShouldExitWith(CliExit.Aborted)
                .ShouldContain("Aborted, nothing was purged.");
        }

        var listed = (await Sform("account", "points", "deleted")).ShouldSucceed();
        Verify($"account points deleted still shows {project} restorable", () =>
        {
            if (!DeletionOutput.IsPendingAndRestorable(listed.TableRow(project), "project"))
            {
                throw listed.Fail($"listed no row \"{project} project … pending … yes\"");
            }
        });

        await EnsureRecentSignInAsync();
        await Step(3, "Run sform account points purge --yes --wait --timeout 15");
        (await Sform(UntilPurged, "account", "points", "purge", project, "--yes", "--wait", "--timeout", WaitMinutes))
            .ShouldSucceed()
            .ShouldNotContain("cannot ask", SformStream.StdErr)
            .ShouldContain($"The purge of the project '{project}' starts within a few minutes; once it starts, it can no longer be restored.")
            .ShouldContain($"The project '{project}' is purged");

        await Step(4, "Run sform account points purge -y with the purged project");
        (await Sform("account", "points", "purge", project, "-y"))
            .ShouldExitWith(CliExit.NoWorkNeeded)
            .ShouldContain($"The project '{project}' is purged already.");
    }

    // ACC-DEL-05: points delete of an organization lists every project in it and deletes them with it; points restore
    // brings them back, and --purge-now --wait purges them.
    // After a fresh sign-in, a disposable organization <O> with two projects of the leased user: sform account points
    // delete <O> in a pseudo terminal prints "# Delete the organization '<O>'" and "Every project of the organization is
    // deleted with it (2):" with "- <O>.<p1>" and "- <O>.<p2>" and the counts; typing <O> prints "Deleted the organization
    // '<O>' with its 2 projects." and the restore hint. account points lists none of the three, and account points deleted
    // the row of <O>: organization, pending, restorable yes. account points restore <O> prints "Restored the organization
    // '<O>'." and "Its projects that were deleted on their own before stay deleted; 'sform account points deleted' lists
    // them.", and account points lists the three again. account points delete <O> -y --purge-now --wait --timeout 15 prints
    // "Deleted the organization '<O>' with its 2 projects." and "The organization '<O>' is purged." with 0, and account
    // points deleted no longer has <O>.
    [Test]
    [TestCase(527)]
    [UserRole(Role.Owner)]
    [FreshSignIn]
    [Terminal]
    [DisposableProject]
    [Covers("account points delete", "arg0", "--purge-now", "--wait")]
    [Covers("account points restore", "arg0")]
    [Covers("account points deleted")]
    public async Task PointsDelete_Organization_WithItsProjects()
    {
        await SignInRecentlyAsync();
        var (organization, projects) = await CreateDisposableOrganizationAsync(projects: 2);
        string[] keys = [organization, .. projects];

        await Step(1, "Run sform account points delete of the organization in a terminal, typing its key");
        await using (var terminal = await StartSformInTerminal("account", "points", "delete", organization))
        {
            await terminal.ExpectAsync($"Delete the organization '{organization}'");
            await terminal.ExpectAsync("Every project of the organization is deleted with it (2):");
            foreach (var project in projects.Order(StringComparer.Ordinal))
            {
                await terminal.ExpectAsync($"- {project}");
            }

            await ExpectPointPreviewAsync(terminal, header: null);
            await terminal.ExpectAsync($"Type the key '{organization}' to delete the organization '{organization}'");
            await terminal.SendLineAsync(organization);
            (await terminal.WaitForExitAsync())
                .ShouldSucceed()
                .ShouldContain($"Deleted the organization '{organization}' with its 2 projects.")
                .ShouldContain($"until then restore it with 'sform account points restore {organization}'.");
        }

        await Step(2, "Run sform account points and sform account points deleted");
        var points = (await Sform("account", "points")).ShouldSucceed();
        foreach (var key in keys)
        {
            points.ShouldNotContain($"- {key} [");
        }

        var deleted = (await Sform("account", "points", "deleted")).ShouldSucceed();
        Verify($"account points deleted lists {organization} as a pending, restorable organization", () =>
        {
            if (!DeletionOutput.IsPendingAndRestorable(deleted.TableRow(organization), "organization"))
            {
                throw deleted.Fail($"listed no row \"{organization} organization … pending … yes\"");
            }
        });

        await Step(3, "Run sform account points restore of the organization, then sform account points");
        (await Sform("account", "points", "restore", organization))
            .ShouldSucceed()
            .ShouldContain($"Restored the organization '{organization}'.")
            .ShouldContain("Its projects that were deleted on their own before stay deleted; 'sform account points deleted' lists them.");
        var restored = (await Sform("account", "points")).ShouldSucceed();
        foreach (var key in keys)
        {
            await Assert.That(AccessPointOutput.RoleOf(restored, key)).IsEqualTo(PlatformRoles.Owner);
        }

        await EnsureRecentSignInAsync();
        await Step(4, "Run sform account points delete of the organization -y --purge-now --wait --timeout 15");
        (await Sform(UntilPurged, "account", "points", "delete", organization, "-y", "--purge-now", "--wait", "--timeout", WaitMinutes))
            .ShouldSucceed()
            .ShouldContain($"Deleted the organization '{organization}' with its 2 projects.")
            .ShouldContain($"The organization '{organization}' is purged");
        var after = (await Sform("account", "points", "deleted")).ShouldSucceed();
        await Assert.That(after.TableRow(organization)).IsNull();
    }

    // ACC-DEL-06: A Contributor and a Reader of a project are refused its delete, restore and purge with 44.
    // After a fresh sign-in, in a disposable project <p>, with a second pool user who is no Owner of Target:Organization
    // granted Contributor and a third granted Reader: the Contributor's account points delete <p> -y and the Reader's
    // account points delete <p> on redirected input end with 44, "No Owner access to '<p>' or to its organization '<org>'."
    // and "Error code: AccessDenied" before any question, and <p> stays. After the Owner deleted <p>, the Contributor's
    // account points restore <p> and the purges (-y) of both end with 44 and the same message, and account points deleted
    // of the Owner still shows <p> pending and restorable.
    [Test]
    [TestCase(528)]
    [UserRole(Role.Owner)]
    [FreshSignIn]
    [DisposableProject]
    [Covers("account points delete")]
    [Covers("account points restore")]
    [Covers("account points purge")]
    public async Task PointsDeletion_ContributorAndReader_Refused()
    {
        await SignInRecentlyAsync();
        var project = await CreateDisposableProjectAsync();
        var contributor = await AsGrantedUserAsync(PlatformRoles.Contributor, NoOwner);
        var reader = await AsGrantedUserAsync(PlatformRoles.Reader, NoOwner);
        var refusal = $"No Owner access to '{project}' or to its organization '{Target.Organization}'.";

        await Step(1, "Run sform account points delete -y as the Contributor");
        ShouldBeRefused(await contributor.Sform("account", "points", "delete", project, "-y"), refusal);
        await Assert.That(await RoleInAccessPointsAsync(project)).IsEqualTo(PlatformRoles.Owner);

        await Step(2, "Run sform account points delete as the Reader with the input redirected");
        ShouldBeRefused(await reader.Sform(new SformRunOptions { Label = "as the Reader, input redirected" }, "account", "points", "delete", project), refusal)
            .ShouldNotContain("cannot ask", SformStream.StdErr);
        await Assert.That(await RoleInAccessPointsAsync(project)).IsEqualTo(PlatformRoles.Owner);

        await Step(3, "Delete the project as the Owner, then run sform account points restore as the Contributor");
        (await Sform("account", "points", "delete", project, "-y")).ShouldSucceed();
        ShouldBeRefused(await contributor.Sform("account", "points", "restore", project), refusal);

        await Step(4, "Run sform account points purge -y as the Contributor and as the Reader");
        ShouldBeRefused(await contributor.Sform("account", "points", "purge", project, "-y"), refusal);
        ShouldBeRefused(await reader.Sform("account", "points", "purge", project, "-y"), refusal);
        var deleted = (await Sform("account", "points", "deleted")).ShouldSucceed();
        Verify($"account points deleted still shows {project} pending and restorable", () =>
        {
            if (!DeletionOutput.IsPendingAndRestorable(deleted.TableRow(project), "project"))
            {
                throw deleted.Fail($"listed no row \"{project} project … pending … yes\"");
            }
        });
    }

    // The refusal of a user without the Owner role: 44, the API's message and its code, nothing deleted, restored or
    // purged.
    private static SformResult ShouldBeRefused(SformResult result, string refusal)
    {
        return result
            .ShouldExitWith(CliExit.Unauthorized)
            .ShouldContain(refusal)
            .ShouldContain("Error code: AccessDenied")
            .ShouldNotContain("Deleted the ")
            .ShouldNotContain("Restored the ")
            .ShouldNotContain("The purge of the ");
    }

    // The preview of an organization's or a project's delete in a terminal: the header (when given), "It removes:" and
    // the label of every count, in sform's order.
    private static async Task ExpectPointPreviewAsync(SformProcess terminal, string? header)
    {
        if (header is not null)
        {
            await terminal.ExpectAsync(header);
        }

        await terminal.ExpectAsync("It removes:");
        foreach (var label in DeletionOutput.PointCounts)
        {
            await terminal.ExpectAsync(label);
        }
    }

    // The role account points lists for the key ("- <key> [<role>]"), null when it is not listed.
    private async Task<string?> RoleInAccessPointsAsync(string key)
    {
        var list = (await Sform(new SformRunOptions { Label = "the access points" }, "account", "points")).ShouldSucceed();
        return AccessPointOutput.RoleOf(list, key);
    }
}

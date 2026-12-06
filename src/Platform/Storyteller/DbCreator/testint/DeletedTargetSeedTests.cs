using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.DbCreator.DataSets;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.DbCreator.IntegrationTests;

// A seed into a deleted organization, project or view (spec 2026-12-06, section 6) is refused before anything is written,
// also as a dry run (exit 2), and the seed of the base access skips a deleted access point.
public class DeletedTargetSeedTests(DbCreatorFixture fixture) : SeedTestsBase(fixture)
{
    private const string Project = "deleted";
    private const string View = "staging";

    private IDeletionService Deletions => Services.GetRequiredService<IDeletionService>();

    [Theory]
    [InlineData(DeletionTargetKind.Organization)]
    [InlineData(DeletionTargetKind.Project)]
    [InlineData(DeletionTargetKind.View)]
    public async Task Seed_IntoADeletedTarget_IsRefusedBeforeAnythingIsWritten_AlsoAsADryRun(DeletionTargetKind kind)
    {
        using var set = new TestSetFolder("deleted")
            .Write("set.json", """{ "Name": "deleted" }""")
            .Write("annotations/rst.billing.json", """{ "Title": "Billing" }""");
        var (organization, owner) = (NewOrganization(), NewOwner());
        (await RunAsync(set, organization, owner)).ShouldBe(ExitCodes.SUCCESS);
        var caller = AccessCaller.Account(owner);

        if (kind == DeletionTargetKind.View)
        {
            await Deletions.DeleteViewAsync(organization, Project, View, caller, Cancellation);
        }
        else
        {
            await Deletions.DeleteAccessPointAsync(kind == DeletionTargetKind.Organization ? organization : $"{organization}.{Project}", caller, Cancellation);
        }

        var stored = await StoredItems.ReadAsync(Services, organization, Project, owner);

        var exception = await Should.ThrowAsync<DataSetException>(() => Seeder.SeedAsync(Request(set, organization, owner), Cancellation));
        exception.Message.ShouldStartWith(kind switch
        {
            DeletionTargetKind.Organization => $"Nothing is seeded: the organization '{organization}' was deleted on ",
            DeletionTargetKind.Project => $"Nothing is seeded: the project '{organization}.{Project}' was deleted on ",
            _ => $"Nothing is seeded: the view '{View}' of the project '{organization}.{Project}' was deleted on ",
        });

        (await RunAsync(set, organization, owner)).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        (await RunAsync(set, organization, owner, dryRun: true)).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        (await StoredItems.ReadAsync(Services, organization, Project, owner)).ShouldBe(stored, "nothing was written");
    }

    [Fact]
    public async Task Seed_ANewProjectOfADeletedOrganization_IsRefused_AndCreatesNothing()
    {
        using var set = new TestSetFolder("deleted").Write("set.json", """{ "Name": "deleted" }""");
        var (organization, owner) = (NewOrganization(), NewOwner());
        (await RunAsync(set, organization, owner)).ShouldBe(ExitCodes.SUCCESS);
        await Deletions.DeleteAccessPointAsync(organization, AccessCaller.Account(owner), Cancellation);

        var command = Command();
        command.Paths = [set.Path];
        (command.Organization, command.Project, command.Owner, command.IsDryRun) = (organization, "fresh", owner, false);

        (await command.OnExecuteAsync(Cancellation)).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        (await Access.GetAccessPointAsync($"{organization}.fresh")).ShouldBeNull();
    }

    // The seed of the base access (the root command) adds no membership to a deleted access point again, and creates no
    // missing project point in a deleted organization; an active point is seeded as ever.
    [Fact]
    public async Task SeedOfTheBaseAccess_SkipsDeletedPoints_AndProjectsOfADeletedOrganization()
    {
        using var set = new TestSetFolder("deleted").Write("set.json", """{ "Name": "deleted" }""");
        var (organization, owner) = (NewOrganization(), NewOwner());
        var (activeOrganization, activeOwner) = (NewOrganization(), NewOwner());
        (await RunAsync(set, organization, owner)).ShouldBe(ExitCodes.SUCCESS);
        (await RunAsync(set, activeOrganization, activeOwner)).ShouldBe(ExitCodes.SUCCESS);
        await Deletions.DeleteAccessPointAsync(organization, AccessCaller.Account(owner), Cancellation);
        var core = Services.GetRequiredService<IContainerRepositoryProvider>().GetCore().Container;
        var seeded = $"dbcreator-seeded-{Guid.NewGuid():N}";
        var roles = new Dictionary<string, AccountRole>
        {
            [organization] = AccountRole.Owner,
            [$"{organization}.{Project}"] = AccountRole.Owner,
            [$"{organization}.missing"] = AccountRole.Owner,
            [activeOrganization] = AccountRole.Reader,
        };
        var before = await StoredItems.ReadAccessAuditAsync(Services, organization);

        await Data.SeedAccountAccessAsync(core, seeded, seeded, "Seeded", roles);

        var account = await Access.GetAccountAsync(seeded);
        account.ShouldNotBeNull();
        account.AccessMap.ShouldBe(new Dictionary<string, AccountRole> { [activeOrganization] = AccountRole.Reader });
        (await Access.GetAccessPointAsync(organization))!.AccessMap.ShouldNotContainKey(seeded);
        (await Access.GetAccessPointAsync($"{organization}.{Project}"))!.AccessMap.ShouldNotContainKey(seeded);
        (await Access.GetAccessPointAsync($"{organization}.missing")).ShouldBeNull();
        (await StoredItems.ReadAccessAuditAsync(Services, organization)).Count.ShouldBe(before.Count, "nothing was recorded");
    }

    // A project point the base access seed creates has its creation time and its instance, as one the API creates.
    [Fact]
    public async Task SeedOfTheBaseAccess_CreatesAMissingPointWithItsCreationTimeAndInstance()
    {
        var organization = NewOrganization();
        var seeded = $"dbcreator-seeded-{Guid.NewGuid():N}";
        var core = Services.GetRequiredService<IContainerRepositoryProvider>().GetCore().Container;

        await Data.SeedAccountAccessAsync(core, seeded, seeded, "Seeded", new Dictionary<string, AccountRole>
        {
            [organization] = AccountRole.Owner,
            [$"{organization}.{Project}"] = AccountRole.Owner,
        });

        var organizationPoint = (await core.ReadItemAsync<AccessPointEntity>($"apt.{organization}", new PartitionKey("access"), cancellationToken: Cancellation)).Resource;
        var projectPoint = (await core.ReadItemAsync<AccessPointEntity>($"apt.{organization}.{Project}", new PartitionKey("access"), cancellationToken: Cancellation)).Resource;
        organizationPoint.CreatedAt.ShouldNotBeNull();
        organizationPoint.Instance.ShouldBeNull();
        projectPoint.CreatedAt.ShouldNotBeNull();
        projectPoint.Instance.ShouldNotBeNull().ShouldMatch("^[0-9a-f]{12}$");
    }

    private static DataSetSeedRequest Request(TestSetFolder set, string organization, string owner)
    {
        return new DataSetSeedRequest
        {
            Paths = [set.Path],
            Organization = organization,
            Project = Project,
            View = View,
            Owner = owner,
        };
    }

    private async Task<int> RunAsync(TestSetFolder set, string organization, string owner, bool dryRun = false)
    {
        var command = Command();
        command.Paths = [set.Path];
        (command.Organization, command.Project, command.View, command.Owner, command.IsDryRun) = (organization, Project, View, owner, dryRun);
        return await command.OnExecuteAsync(Cancellation);
    }
}

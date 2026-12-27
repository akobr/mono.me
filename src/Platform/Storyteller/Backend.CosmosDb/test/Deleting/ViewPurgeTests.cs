#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using FluentAssertions;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The purge of a view (spec 2026-12-06, section 7 and decision 12): the view's items leave the project's shared
// partitions, with its key/value partition, its registration and seed records and its key/value audit events; the other
// views of the project, its usage, the same-named view of a sibling project and of a legacy dotted sibling stay. Its
// tombstone goes with a ViewPurged record, and the name may be used again.
public class ViewPurgeTests(Startup startup)
    : DeletionWorkerTestsBase(startup)
{
    [Fact]
    public async Task Purge_RemovesOnlyTheView_AndKeepsTheSameNamedViewOfASiblingProject()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync("web");
        await CreateProjectAsync(organization, ownerId, "shop");
        await SeedProjectAsync(organization, "web", ownerId);
        await SeedProjectAsync(organization, "shop", ownerId);
        await SeedAsync(organization, "web.v2.rst.crm", "staging.rst.crm", ("ViewName", Staging));
        await Core.UpsertItemAsync(
            new Entities.Access.AccessPointEntity { Key = $"{organization}.web.v2", AccessMap = new() { [ownerId] = AccountRole.Owner } },
            new Microsoft.Azure.Cosmos.PartitionKey(Entities.Access.AccessPointEntity.Partition),
            cancellationToken: Cancellation);
        var before = await ListItemsAsync(organization);

        var deletion = await CreateDeletions().DeleteViewAsync(organization, "web", Staging, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();

        (await RunAsync(CreateWorker(), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Report.Items.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["rst"] = 1,
            ["template"] = 1,
            ["kv"] = 2,
            ["meta"] = 2,
            ["audit"] = 1,
            ["transfer"] = 1,
        });
        job.Report.Machines.Should().Be(0);
        job.Report.Archives.Should().Be(2);
        Archives.Prefixes.Should().Equal($"{organization}/web/{Staging}/");
        Eraser.Calls.Should().BeEmpty("a view has no keys of its own");
        IdentityProvider.Calls.Where(call => call.StartsWith("delete:", StringComparison.Ordinal)).Should().BeEmpty();

        // exactly the view's items are gone
        var removed = before.Except(await ListItemsAsync(organization)).Select(item => (item.PartitionKey, item.Id)).ToList();
        removed.Should().BeEquivalentTo(new[]
        {
            ("web.rst.crm", "staging.rst.crm"),
            ("web.template", "staging.gen.rst"),
            ("web.kv.staging", "kv.k1"),
            ("web.kv.staging", "kvv.k1.1"),
            ("web.meta", "view.staging"),
            ("web.meta", "seed.staging.core"),
            ("web.audit", "kva.2"),
            ("web.transfer", "staging.exp.1"),
        });

        // the tombstone goes, with the record of the purge; the view may be created again
        var point = await ReadPointAsync(projectKey);
        point.DeletedViews.Should().BeNullOrEmpty();
        point.Deletion.Should().BeNull();
        var record = (await ReadRecordsAsync(projectKey)).Single(entry => entry.Action == AccessAuditAction.ViewPurged);
        record.Target!.Kind.Should().Be(AccessAuditTargetKind.View);
        record.Target.Id.Should().Be(Staging);
        record.Detail.Should().Be("purged after the restore window");

        // discovery leaves out the legacy sibling's partitions, which start with "web." too and still hold the name
        (await Views.GetViewsAsync(organization, "web", discover: true)).Select(view => view.Name).Should().NotContain(Staging);
        await Views.CreateViewAsync(organization, "web", new ViewCreate { Name = Staging }, AuditActor.Account(ownerId));
    }

    // Next to the legacy projects "web.kv" and "web.rst", whose prefixes the view's own partitions have: a view named
    // "meta" shares its key/value partition "web.kv.meta" with the views and seed records of "web.kv".
    [Theory]
    [InlineData(Staging)]
    [InlineData("meta")]
    public async Task Purge_NextToLegacyProjectsNamedLikeAPartition_RemovesTheViewOfItsProjectOnly(string view)
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync("web");
        await CreateLegacyProjectAsync(organization, "web.kv", ownerId);
        await CreateLegacyProjectAsync(organization, "web.rst", ownerId);
        await SeedProjectAsync(organization, "web.kv", ownerId);
        await SeedProjectAsync(organization, "web.rst", ownerId);
        await SeedAsync(organization, "web.rst.crm", $"{view}.rst.crm", ("ViewName", view), ("ProjectName", "web"), ("AnnotationType", "Responsibility"));
        await SeedAsync(organization, $"web.kv.{view}", "kv.k1", ("ViewName", view), ("ProjectName", "web"));
        await SeedAsync(organization, "web.rst.crm", "default.rst.crm", ("ViewName", "default"), ("ProjectName", "web"), ("AnnotationType", "Responsibility"));
        var before = await ListItemsAsync(organization);

        var deletion = await CreateDeletions().DeleteViewAsync(organization, "web", view, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        (await RunAsync(CreateWorker(), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        before.Except(await ListItemsAsync(organization)).Select(item => (item.PartitionKey, item.Id)).Should().BeEquivalentTo(new[]
        {
            ("web.rst.crm", $"{view}.rst.crm"),
            ($"web.kv.{view}", "kv.k1"),
        });
    }
}

using System;
using System.Linq;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The view registry next to view tombstones (spec 2026-12-06, section 6): deleted views are left out of the list, registered
// or discovered, unless asked for, and a deleted view's name is neither registered nor described again.
public class DeletedViewServiceTests(Startup startup)
    : DeletionTestsBase(startup)
{
    private IViewService Views => Context.Services.GetRequiredService<IViewService>();

    private IAnnotationService Annotations => Context.Services.GetRequiredService<IAnnotationService>();

    [Fact]
    public async Task GetViews_LeavesOutDeletedViews_UnlessAskedFor()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        await Views.CreateViewAsync(organization, "base", new ViewCreate { Name = "rollout", Description = "The rollout." }, AuditActor.Account(ownerId));
        await Views.CreateViewAsync(organization, "base", new ViewCreate { Name = "kept" }, AuditActor.Account(ownerId));
        await CreateResponsibilityAsync(organization, "base", "hidden");
        await CreateResponsibilityAsync(organization, "base", "found");
        var service = CreateService();
        var rollout = await service.DeleteViewAsync(organization, "base", "rollout", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var hidden = await service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var registered = await Views.GetViewsAsync(organization, "base", discover: false);
        var discovered = await Views.GetViewsAsync(organization, "base", discover: true);
        var withDeleted = await Views.GetViewsAsync(organization, "base", discover: false, includeDeleted: true);
        var everything = await Views.GetViewsAsync(organization, "base", discover: true, includeDeleted: true);

        registered.Select(view => view.Name).Should().Equal(Constants.DefaultViewName, "kept");
        discovered.Select(view => view.Name).Should().Equal(Constants.DefaultViewName, "found", "kept");
        registered.Concat(discovered).Should().OnlyContain(view => view.Deletion == null);

        withDeleted.Select(view => view.Name).Should().Equal(Constants.DefaultViewName, "hidden", "kept", "rollout");
        var deletedRollout = withDeleted.Single(view => view.Name == "rollout");
        deletedRollout.IsRegistered.Should().BeTrue();
        deletedRollout.Description.Should().Be("The rollout.", "the registration stays until the purge");
        deletedRollout.Deletion.Should().BeEquivalentTo(new { Kind = DeletionTargetKind.View, View = "rollout", rollout.DeletionId, Organization = organization, Project = "base" });
        var deletedHidden = withDeleted.Single(view => view.Name == "hidden");
        deletedHidden.IsRegistered.Should().BeFalse("it was implicit when it was deleted");
        deletedHidden.Deletion!.DeletionId.Should().Be(hidden.DeletionId);
        withDeleted.Single(view => view.Name == "kept").Deletion.Should().BeNull();

        everything.Select(view => view.Name).Should().Equal(Constants.DefaultViewName, "found", "hidden", "kept", "rollout");
        everything.Single(view => view.Name == "hidden").Deletion.Should().NotBeNull();
    }

    [Fact]
    public async Task CreateAndUpdate_OfADeletedView_AreViewDeletedAsAConflict()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await Views.CreateViewAsync(organization, "base", new ViewCreate { Name = "rollout", Description = "Before." }, AuditActor.Account(ownerId));
        await CreateResponsibilityAsync(organization, "base", "hidden");
        var service = CreateService();
        await service.DeleteViewAsync(organization, "base", "rollout", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var create = () => Views.CreateViewAsync(organization, "base", new ViewCreate { Name = "hidden" }, AuditActor.Account(ownerId));
        var update = () => Views.UpdateViewAsync(organization, "base", "rollout", new ViewUpdate { Description = "After." }, AuditActor.Account(ownerId));
        var register = () => Views.UpdateViewAsync(organization, "base", "hidden", new ViewUpdate { Description = "Registered." }, AuditActor.Account(ownerId));

        foreach (var refusal in new[] { create, update, register })
        {
            var exception = (await refusal.Should().ThrowAsync<TargetDeletedException>()).Which;
            exception.ErrorCode.Should().Be(ErrorCodes.ViewDeleted);
            exception.AsConflict.Should().BeTrue();
        }

        var views = await Views.GetViewsAsync(organization, "base", discover: false, includeDeleted: true);
        views.Single(view => view.Name == "rollout").Description.Should().Be("Before.");
        views.Single(view => view.Name == "hidden").IsRegistered.Should().BeFalse();

        // another view of the project is registered as ever; a restored view takes its description again
        await Views.CreateViewAsync(organization, "base", new ViewCreate { Name = "other" }, AuditActor.Account(ownerId));
        await service.RestoreViewAsync(organization, "base", "rollout", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        (await Views.UpdateViewAsync(organization, "base", "rollout", new ViewUpdate { Description = "After." }, AuditActor.Account(ownerId))).Description.Should().Be("After.");
        (await ReadPointAsync(projectKey)).DeletedViews.Should().ContainKey("hidden").And.HaveCount(1);
    }

    [Fact]
    public async Task CreateView_InADeletedProjectOrOrganization_IsTheAncestorsDeletion()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        var service = CreateService();
        await service.DeleteAccessPointAsync(webKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var inProject = () => Views.CreateViewAsync(organization, "web", new ViewCreate { Name = "rollout" }, AuditActor.Account(ownerId));
        var projectRefusal = (await inProject.Should().ThrowAsync<TargetDeletedException>()).Which;
        projectRefusal.ErrorCode.Should().Be(ErrorCodes.ProjectDeleted);
        projectRefusal.AsConflict.Should().BeFalse();

        await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var inOrganization = () => Views.UpdateViewAsync(organization, projectKey.Split('.')[1], "rollout", new ViewUpdate(), AuditActor.Account(ownerId));
        (await inOrganization.Should().ThrowAsync<TargetDeletedException>()).Which.ErrorCode.Should().Be(ErrorCodes.OrganizationDeleted);
    }

    private Task CreateResponsibilityAsync(string organization, string project, string view)
    {
        return Annotations.CreateAnnotationAsync(organization, new Responsibility
        {
            AnnotationKey = AnnotationKey.CreateResponsibility("billing"),
            AnnotationType = AnnotationType.Responsibility,
            Name = "billing",
            ProjectName = project,
            ViewName = view,
        });
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Annotating;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.DbCreator.DataSets;

// Makes the target of a seed exist, through the access model and the view registry as the API does: the owner's
// account, a missing organization and project with the owner as Owner, and a view other than "default". An existing
// project is used as it is (its access is not changed), and only when the owner administers it, which also lets the
// seed give it the project settings of a set when it has none (the API's rule for them). A deleted organization, project
// or view is never seeded nor created again. The data services check none of this, so it runs first.
public sealed class DataSetProvisioner
{
    private readonly IAccessService _access;
    private readonly IViewService _views;
    private readonly ILogger<DataSetProvisioner> _logger;

    public DataSetProvisioner(IAccessService access, IViewService views, ILogger<DataSetProvisioner> logger)
    {
        _access = access;
        _views = views;
        _logger = logger;
    }

    // DataSetException, before anything is written, for a name that breaks the rules, for a deleted organization,
    // project or view (restorable, or purged with its name not free yet), and for a missing project of an organization
    // the owner does not own (the seed never takes an organization over); also for a name, an access or a deletion that
    // the access model or the view registry refuses after all. A dry run writes nothing, refuses the same, and reports
    // what it would create.
    public async Task<DataSetProvisioning> ProvisionAsync(
        DataSetTarget target,
        DataSetOwner owner,
        string? projectDescription,
        string? viewDescription,
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        var organizationPoint = await _access.GetAccessPointAsync(target.Organization);
        var projectPoint = await _access.GetAccessPointAsync(target.ProjectKey);

        target.EnsureNames(isNewOrganization: organizationPoint is null);

        // ancestor first: a project of a deleted organization is deleted with it, a view of a deleted project too
        EnsureNotDeleted(organizationPoint?.Deletion ?? projectPoint?.Deletion);

        // the views of an existing project, deleted ones included, so a deleted view is refused before any write; a new
        // project has none
        IReadOnlyList<View>? views = null;

        if (projectPoint is not null && !target.IsDefaultView)
        {
            views = await _views.GetViewsAsync(target.Organization, target.Project, discover: false, includeDeleted: true);
            EnsureNotDeleted(views.FirstOrDefault(view => view.Name == target.View)?.Deletion);
        }

        if (projectPoint is null
            && organizationPoint is not null
            && (!organizationPoint.AccessMap.TryGetValue(owner.Id, out var role) || role != AccountRole.Owner))
        {
            throw new DataSetException(
                $"The organization '{target.Organization}' exists, and the owner '{owner.Id}' is not its Owner, so the project '{target.Project}' is not created there: give an Owner of the organization as the owner, or another organization.");
        }

        // an existing project is seeded only for someone who may import into it (Administrator or Owner, as the API's
        // import requires), so a typo in the target never writes into a project of someone else
        if (projectPoint is not null)
        {
            EnsureAdministers(projectPoint, target, owner);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // first, so creating the project mirrors the membership into the account
        var isAccountCreated = await _access.GetAccountAsync(owner.Id) is null;

        if (isAccountCreated && !dryRun)
        {
            try
            {
                await _access.CreateAccountAsync(new AccountCreate { IdentityId = owner.Id, UserName = owner.UserName, Name = owner.Name }, AccessCaller.System);
                _logger.LogInformation("Created the account {AccountId} of the owner.", owner.Id);
            }
            catch (ConflictException exception) when (exception.ErrorCode == ErrorCodes.AccountExists)
            {
                isAccountCreated = false;
            }
        }

        var isProjectCreated = projectPoint is null;

        if (isProjectCreated && !dryRun)
        {
            try
            {
                await _access.CreateAccessPointAsync(new AccessPointCreate
                {
                    OwnerId = owner.Id,
                    Organization = target.Organization,
                    Project = target.Project,
                    ProjectDescription = projectDescription,
                }, AccessCaller.System);
                _logger.LogInformation("Created the project {ProjectKey} with the owner {AccountId}.", target.ProjectKey, owner.Id);
            }
            catch (TargetDeletedException exception)
            {
                // the organization was deleted in the meantime
                throw Deleted(exception.Notice, exception);
            }
            catch (ConflictException exception) when (exception.ErrorCode == ErrorCodes.AccessPointExists)
            {
                // created by someone else in the meantime: used as it is, when it is active and the owner administers it;
                // a name deleted or purged in the meantime (not free yet) is refused
                isProjectCreated = false;
                var createdPoint = await _access.GetAccessPointAsync(target.ProjectKey);
                var currentOrganization = await _access.GetAccessPointAsync(target.Organization);
                EnsureNotDeleted(currentOrganization?.Deletion ?? createdPoint?.Deletion, exception);

                if (createdPoint is not null)
                {
                    EnsureAdministers(createdPoint, target, owner);
                }
            }
            catch (ConflictException exception)
            {
                // another rule of the access model, such as one personal organization per account
                throw new DataSetException(exception.Message, exception);
            }
            catch (AccessDeniedException exception)
            {
                throw new DataSetException(exception.Message, exception);
            }
            catch (InvalidInputException exception)
            {
                // the access model checks the names too; EnsureNames applies its rules first, so this is a safety net
                throw new DataSetException(exception.Message, exception);
            }
        }

        var isViewRegistered = false;

        if (!target.IsDefaultView)
        {
            views ??= await _views.GetViewsAsync(target.Organization, target.Project, discover: false, includeDeleted: true);
            isViewRegistered = !views.Any(view => view.Name == target.View && view.IsRegistered);

            if (isViewRegistered && !dryRun)
            {
                try
                {
                    await _views.CreateViewAsync(
                        target.Organization,
                        target.Project,
                        new ViewCreate { Name = target.View, Description = viewDescription },
                        AuditActor.System);
                    _logger.LogInformation("Registered the view {View} of {ProjectKey}.", target.View, target.ProjectKey);
                }
                catch (ConflictException exception) when (exception.ErrorCode == ErrorCodes.ViewExists)
                {
                    isViewRegistered = false;
                }
                catch (ConflictException exception)
                {
                    throw new DataSetException(exception.Message, exception);
                }
                catch (TargetDeletedException exception)
                {
                    // the view, its project or its organization was deleted in the meantime (409 ViewDeleted, or 404)
                    throw Deleted(exception.Notice, exception);
                }
                catch (InvalidInputException exception)
                {
                    throw new DataSetException(exception.Message, exception);
                }
            }
        }

        return new DataSetProvisioning(
            isAccountCreated,
            isProjectCreated && organizationPoint is null,
            isProjectCreated,
            isViewRegistered);
    }

    // DataSetException for a deleted target: its stamp, the ancestor's first.
    private static void EnsureNotDeleted(DeletionNotice? deletion, Exception? innerException = null)
    {
        if (deletion is not null)
        {
            throw Deleted(deletion, innerException);
        }
    }

    private static DataSetException Deleted(DeletionNotice deletion, Exception? innerException)
    {
        var target = deletion.Kind switch
        {
            DeletionTargetKind.Organization => $"the organization '{deletion.Organization}'",
            DeletionTargetKind.Project => $"the project '{deletion.Organization}.{deletion.Project}'",
            _ => $"the view '{deletion.View}' of the project '{deletion.Organization}.{deletion.Project}'",
        };

        return new DataSetException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Nothing is seeded: {target} was deleted on {deletion.DeletedAt:u} (restorable until {deletion.PurgeAfter:u}). Restore it first, or seed another target."),
            innerException);
    }

    private static void EnsureAdministers(AccessPoint project, DataSetTarget target, DataSetOwner owner)
    {
        if (!project.AccessMap.TryGetValue(owner.Id, out var role) || role < AccountRole.Administrator)
        {
            throw new DataSetException(
                $"The project '{target.ProjectKey}' exists, and the owner '{owner.Id}' is not its Administrator or Owner, so nothing is seeded there: give an Administrator or Owner of the project as the owner, or another project.");
        }
    }
}

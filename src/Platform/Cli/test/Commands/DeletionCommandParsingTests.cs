using _42.Platform.Cli.Commands.AccessPoints;
using _42.Platform.Cli.Commands.Views;
using _42.Platform.Cli.UnitTests.Telemetry;
using McMaster.Extensions.CommandLineUtils.Abstractions;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// The command lines of the deletion commands (spec 424-390, 18), parsed by the tree of sform as the host builds it.
public class DeletionCommandParsingTests
{
    [Fact]
    public void PointsDelete_TakesTheKeyAndEveryOption()
    {
        var command = Parse<AccessPointDeleteCommand>("account", "points", "delete", "acme.web", "-y", "--purge-now", "--wait", "--timeout", "5");

        command.Key.ShouldBe("acme.web");
        command.Yes.ShouldBeTrue();
        command.PurgeNow.ShouldBeTrue();
        command.Wait.ShouldBeTrue();
        command.TimeoutMinutes.ShouldBe(5);
    }

    [Fact]
    public void PointsDelete_WaitsAnHourByDefault_AndAsks()
    {
        var command = Parse<AccessPointDeleteCommand>("account", "points", "delete", "acme");

        command.Key.ShouldBe("acme");
        command.Yes.ShouldBeFalse();
        command.PurgeNow.ShouldBeFalse();
        command.Wait.ShouldBeFalse();
        command.TimeoutMinutes.ShouldBe(60);
    }

    [Fact]
    public void PointsPurge_TakesTheKeyYesWaitAndTimeout()
    {
        var command = Parse<AccessPointPurgeCommand>("account", "points", "purge", "acme", "--yes", "--wait", "--timeout", "15");

        command.Key.ShouldBe("acme");
        command.Yes.ShouldBeTrue();
        command.Wait.ShouldBeTrue();
        command.TimeoutMinutes.ShouldBe(15);
    }

    [Fact]
    public void PointsRestore_TakesTheKey()
    {
        Parse<AccessPointRestoreCommand>("account", "points", "restore", "acme.web").Key.ShouldBe("acme.web");
    }

    [Fact]
    public void PointsDeleted_TakesNoArgument()
    {
        Parse<AccessPointDeletedCommand>("account", "points", "deleted").ShouldNotBeNull();
    }

    [Fact]
    public void ViewsDelete_TakesTheViewAndTheProjectOfTheContext()
    {
        var command = Parse<ViewDeleteCommand>("story", "views", "delete", "preview", "-y", "--purge-now", "--wait", "--timeout", "3", "-p", "acme.web");

        command.View.ShouldBe("preview");
        command.ProjectKey.ShouldBe("acme.web");
        command.ViewName.ShouldBeNull();
        command.Yes.ShouldBeTrue();
        command.PurgeNow.ShouldBeTrue();
        command.Wait.ShouldBeTrue();
        command.TimeoutMinutes.ShouldBe(3);
    }

    [Fact]
    public void ViewsList_TakesIncludeDeleted()
    {
        Parse<ViewListCommand>("story", "views", "list", "--include-deleted").IncludeDeleted.ShouldBeTrue();
    }

    [Fact]
    public void ViewsCreate_TakesTheViewAndTheDescription()
    {
        var command = Parse<ViewCreateCommand>("story", "views", "create", "preview", "-d", "Next release");

        command.View.ShouldBe("preview");
        command.Description.ShouldBe("Next release");
    }

    [Fact]
    public void ViewsRestore_TakesTheViewAndV()
    {
        var command = Parse<ViewRestoreCommand>("story", "views", "restore", "preview", "-v", "preview");

        command.View.ShouldBe("preview");
        command.ViewName.ShouldBe("preview");
    }

    private static TCommand Parse<TCommand>(params string[] args)
        where TCommand : class
    {
        var result = SformApplication.Create().Parse(args);
        return ((IModelAccessor)result.SelectedCommand).GetModel().ShouldBeOfType<TCommand>();
    }
}

using _42.Platform.Storyteller.Deleting;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Deleting;

// The texts a purge keeps: its last error on one line of at most 500 characters, and the detail of its record.
public class DeletionErrorsTests
{
    [Fact]
    public void Describe_AStorytellerException_IsItsMessage()
    {
        DeletionErrors.Describe(new ConflictException("The vault refused it.")).ShouldBe("The vault refused it.");
    }

    [Fact]
    public void Describe_AnotherException_NamesItsType()
    {
        DeletionErrors.Describe(new InvalidOperationException("Line one.\nLine two.")).ShouldBe("InvalidOperationException: Line one. Line two.");
    }

    [Fact]
    public void Truncate_ALongText_KeepsAtMostTheLimit()
    {
        var text = new string('x', 2000);

        var truncated = DeletionErrors.Truncate(text);

        truncated.Length.ShouldBe(DeletionErrors.MaxLastErrorLength);
        truncated.ShouldEndWith("...");
        DeletionErrors.Truncate("short").ShouldBe("short");
    }

    [Fact]
    public void PurgeDetail_TellsAPurgeAtOnceFromOneAfterTheWindow()
    {
        var purgeAfter = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        DeletionErrors.PurgeDetail(null, purgeAfter).ShouldBe("purged after the restore window");
        DeletionErrors.PurgeDetail(purgeAfter.AddDays(-3), purgeAfter).ShouldBe("purged at once");
        DeletionErrors.PurgeDetail(purgeAfter.AddMinutes(5), purgeAfter).ShouldBe("purged after the restore window");
    }

    [Fact]
    public void ManagedHsmBindingNote_NamesTheSettingToRemove()
    {
        DeletionErrors.ManagedHsmBindingNote("acme").ShouldContain("KeyValues:Protection:OrganizationManagedHsms:acme");
    }
}

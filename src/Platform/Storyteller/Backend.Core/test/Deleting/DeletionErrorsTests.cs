using _42.Platform.Storyteller.Deleting;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Deleting;

// The texts a purge keeps: its last error on one line of at most 500 characters, and the detail of its record.
public class DeletionErrorsTests
{
    [Fact]
    public void Describe_AStorytellerException_IsItsMessage()
    {
        DeletionErrors.Describe(DeletionStage.Keys, new ConflictException("Line one.\nLine two."), status: 409).ShouldBe("Line one. Line two.");
    }

    // The Owners of the target read it: the text of a service, which may name the deployment's resources, stays in the log.
    [Theory]
    [InlineData(DeletionStage.Machines, "Deleting the machines failed (HTTP 403).")]
    [InlineData(DeletionStage.Credentials, "Deleting the shared certificates and the trusted issuers failed (HTTP 403).")]
    [InlineData(DeletionStage.Data, "Deleting the data failed (HTTP 403).")]
    [InlineData(DeletionStage.Keys, "Deleting the encryption keys failed (HTTP 403).")]
    [InlineData(DeletionStage.Archives, "Deleting the export and import archives failed (HTTP 403).")]
    [InlineData(DeletionStage.Invitations, "Deleting the invitations failed (HTTP 403).")]
    [InlineData(DeletionStage.Accounts, "Removing the target from the accounts failed (HTTP 403).")]
    [InlineData(DeletionStage.Sweep, "Deleting the data failed (HTTP 403).")]
    [InlineData(DeletionStage.Finalize, "Finishing the purge failed (HTTP 403).")]
    public void Describe_AnotherException_IsTheStageAndTheStatus_WithoutItsMessage(DeletionStage stage, string expected)
    {
        var exception = new InvalidOperationException("Caller oid=0b7c /subscriptions/5f1e/resourceGroups/prod is not authorized.");

        DeletionErrors.Describe(stage, exception, status: 403).ShouldBe(expected);
        DeletionErrors.Describe(stage, exception).ShouldBe(expected.Replace(" (HTTP 403)", string.Empty, StringComparison.Ordinal));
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

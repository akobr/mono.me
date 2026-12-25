using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace _42.Platform.Storyteller.Access.Certificates.UnitTests;

// The delete of a machine removes what its kind has, and a certificate that could not be revoked fails the delete: the
// access service then keeps the machine, so the delete can be repeated.
public class PolicyAwareRevocationTests
{
    private const string MachineId = "machine-1";

    private readonly Mock<IApiKeyHashStore> _hashStore = new(MockBehavior.Strict);
    private readonly Mock<IClientCertificateStore> _certificateStore = new(MockBehavior.Strict);
    private readonly Mock<ILogger<PolicyAwareMachineAccessService>> _logger = new();
    private readonly List<string> _calls = [];

    public PolicyAwareRevocationTests()
    {
        _hashStore
            .Setup(store => store.DeleteAsync("org1", "proj1", MachineId))
            .Callback(() => _calls.Add("key"))
            .ReturnsAsync(true);
        _certificateStore
            .Setup(store => store.RevokeAsync("org1", "proj1", MachineId))
            .Callback(() => _calls.Add("certificate"))
            .Returns(Task.CompletedTask);
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, false, "key")]
    [InlineData(MachineCredentialKind.Certificate, false, "certificate")]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, false, "key,certificate")]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true, "key")]
    public async Task Delete_RemovesWhatTheKindHas_TheKeyFirst(MachineCredentialKind kind, bool usesSharedCertificate, string expected)
    {
        var deleted = await CreateService().DeleteMachineAccessAsync(Machine(kind, usesSharedCertificate), "org1", "proj1");

        deleted.ShouldBeTrue();
        _calls.ShouldBe(expected.Split(','));
    }

    [Theory]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Delete_WhoseRevocationFails_ThrowsTheFailure_AndLogsIt(MachineCredentialKind kind)
    {
        var failure = FailTheRevocation();

        var exception = await Should.ThrowAsync<TimeoutException>(
            () => CreateService().DeleteMachineAccessAsync(Machine(kind), "org1", "proj1"));

        exception.ShouldBeSameAs(failure);
        ShouldBeLogged(failure);
    }

    // The first delete removed the key and stopped at the certificate; the repeated one finds no key.
    [Fact]
    public async Task Delete_WhoseKeyIsAlreadyGone_StillRevokesTheCertificate()
    {
        _hashStore
            .Setup(store => store.DeleteAsync("org1", "proj1", MachineId))
            .Callback(() => _calls.Add("key"))
            .ReturnsAsync(false);

        await CreateService().DeleteMachineAccessAsync(Machine(MachineCredentialKind.CertificateAndApiKey), "org1", "proj1");

        _calls.ShouldBe(["key", "certificate"]);
    }

    [Fact]
    public async Task Delete_WhoseKeyCannotBeRemoved_ThrowsTheFailure()
    {
        var failure = new TimeoutException("The key store did not answer.");
        _hashStore.Setup(store => store.DeleteAsync("org1", "proj1", MachineId)).ThrowsAsync(failure);

        var exception = await Should.ThrowAsync<TimeoutException>(
            () => CreateService().DeleteMachineAccessAsync(Machine(MachineCredentialKind.CertificateAndApiKey), "org1", "proj1"));

        exception.ShouldBeSameAs(failure);
        _calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Delete_ById_RemovesBoth_AndThrowsAFailedRevocation()
    {
        (await CreateService().DeleteMachineAccessAsync(MachineId, "org1", "proj1")).ShouldBeTrue();
        _calls.ShouldBe(["key", "certificate"]);

        var failure = FailTheRevocation();
        var exception = await Should.ThrowAsync<TimeoutException>(() => CreateService().DeleteMachineAccessAsync(MachineId, "org1", "proj1"));

        exception.ShouldBeSameAs(failure);
        ShouldBeLogged(failure);
    }

    // Nothing says what its credential is, so nothing says that it is gone.
    [Fact]
    public async Task Delete_OfAnUnknownKind_IsRefused()
    {
        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => CreateService().DeleteMachineAccessAsync(Machine((MachineCredentialKind)99), "org1", "proj1"));

        exception.Message.ShouldBe("Unknown credential kind: 99");
        _calls.ShouldBeEmpty();
    }

    private static MachineAccess Machine(MachineCredentialKind kind, bool usesSharedCertificate = false)
    {
        return new MachineAccess
        {
            Id = MachineId,
            ObjectId = MachineId,
            AccessKey = "2s.***",
            Scopes = [MachineScope.AnnotationRead],
            CredentialKind = kind,
            UsesSharedCertificate = usesSharedCertificate,
        };
    }

    private TimeoutException FailTheRevocation()
    {
        var failure = new TimeoutException("The certificate store did not answer.");
        _certificateStore.Setup(store => store.RevokeAsync("org1", "proj1", MachineId)).ThrowsAsync(failure);
        return failure;
    }

    // The cleanup of a failed creation swallows the exception, so this line is its only trace; access-audit.md names it.
    private void ShouldBeLogged(Exception failure)
    {
        _logger.Verify(
            logger => logger.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString() == $"Failed to revoke certificate for {MachineId}"),
                failure,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    private PolicyAwareMachineAccessService CreateService()
    {
        var options = Options.Create(TestCertificateHelper.DefaultOptions);

        return new PolicyAwareMachineAccessService(
            new ApiKeyMachineAccessService(_hashStore.Object),
            new CertificateMachineAccessService(Mock.Of<IClientCertificateAuthority>(), _certificateStore.Object, options, NullLogger<CertificateMachineAccessService>.Instance),
            Mock.Of<IMachineAuthenticationPolicyStore>(),
            options,
            _logger.Object);
    }
}

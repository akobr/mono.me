using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Features;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace _42.Platform.Storyteller.Access.Certificates.UnitTests;

// The delete cleans up what a machine has outside its document, by the kind it was created with. A certificate ends with
// the document, so there is nothing to revoke, and a cleanup that fails is never swallowed (424-439).
// The hash store is strict, so any call a test does not expect fails it.
public class PolicyAwareDeleteTests
{
    private const string MachineId = "3b0f9d3e-8f43-4a8e-9a0c-2f7d3c1e5b6a";

    private readonly Mock<IApiKeyHashStore> _hashStore = new(MockBehavior.Strict);
    private readonly Mock<IClientCertificateAuthority> _authority = new(MockBehavior.Strict);

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Delete_OfAMachineWithAnApiKey_ClearsItsHash(MachineCredentialKind kind)
    {
        _hashStore.Setup(store => store.DeleteAsync("org1", "proj1", MachineId)).ReturnsAsync(true);

        (await CreateRouter().DeleteMachineAccessAsync(Access(kind), "org1", "proj1")).ShouldBeTrue();

        _hashStore.Verify(store => store.DeleteAsync("org1", "proj1", MachineId), Times.Once);
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Delete_WhenTheHashIsNotCleared_ReachesTheCaller(MachineCredentialKind kind)
    {
        var failure = new HttpRequestException("The storage is not available.");
        _hashStore.Setup(store => store.DeleteAsync("org1", "proj1", MachineId)).ThrowsAsync(failure);

        var exception = await Should.ThrowAsync<HttpRequestException>(
            () => CreateRouter().DeleteMachineAccessAsync(Access(kind), "org1", "proj1"));

        exception.ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task Delete_OfACertificateMachine_HasNothingToCleanUp()
    {
        (await CreateRouter().DeleteMachineAccessAsync(Access(MachineCredentialKind.Certificate), "org1", "proj1")).ShouldBeTrue();

        _hashStore.VerifyNoOtherCalls();
    }

    // Nothing says what its credential is, so nothing says that it is gone.
    [Fact]
    public async Task Delete_OfAnUnknownKind_IsRefused()
    {
        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => CreateRouter().DeleteMachineAccessAsync(Access((MachineCredentialKind)99), "org1", "proj1"));

        exception.Message.ShouldBe("Unknown credential kind: 99");
        _hashStore.VerifyNoOtherCalls();
    }

    private static MachineAccess Access(MachineCredentialKind kind)
    {
        return new MachineAccess
        {
            Id = MachineId,
            ObjectId = MachineId,
            AccessKey = "***",
            Scopes = [MachineScope.AnnotationRead],
            CredentialKind = kind,
        };
    }

    private PolicyAwareMachineAccessService CreateRouter()
    {
        var options = Options.Create(TestCertificateHelper.DefaultOptions);

        return new PolicyAwareMachineAccessService(
            new ApiKeyMachineAccessService(_hashStore.Object),
            new CertificateMachineAccessService(_authority.Object, options),
            Mock.Of<IMachineAuthenticationPolicyStore>(),
            new AppSettingsAvailability(options.Value),
            UnlimitedOrganizationPlans.Instance,
            NullLogger<PolicyAwareMachineAccessService>.Instance);
    }
}

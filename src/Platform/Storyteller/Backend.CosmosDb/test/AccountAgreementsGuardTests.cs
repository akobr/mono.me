#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// A business accepts the Data Processing Agreement and a private person doesn't. The API never builds anything else,
// and the service refuses it before it touches the database: the strict provider fails any call to it. No database:
// outside the CosmosDb collection.
public class AccountAgreementsGuardTests
{
    private readonly CosmosAccessService _access = new(
        new Mock<IContainerRepositoryProvider>(MockBehavior.Strict).Object,
        Options.Create(new JsonSerializerOptions()));

    public static TheoryData<string, string?> Inconsistent => new()
    {
        { AgreementSignUps.Business, null },
        { AgreementSignUps.Business, string.Empty },
        { AgreementSignUps.Consumer, "0.1" },
    };

    [Theory]
    [MemberData(nameof(Inconsistent))]
    public async Task AcceptAgreements_CapacityAndDataProcessingVersionThatDontFit_AreRefusedBeforeAnyWrite(string signedUpAs, string? dataProcessingVersion)
    {
        var act = () => _access.AcceptAgreementsAsync("user-1", Acceptance(signedUpAs, dataProcessingVersion), AccessCaller.System);

        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("acceptance");
    }

    [Theory]
    [MemberData(nameof(Inconsistent))]
    public async Task CreateAccount_CapacityAndDataProcessingVersionThatDontFit_AreRefusedBeforeAnyWrite(string signedUpAs, string? dataProcessingVersion)
    {
        var act = () => _access.CreateAccountAsync(
            new AccountCreate { IdentityId = "user-1", UserName = "ada@example.com", Name = "Ada", Agreement = Acceptance(signedUpAs, dataProcessingVersion) },
            AccessCaller.System);

        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("acceptance");
    }

    private static AgreementAcceptanceCreate Acceptance(string signedUpAs, string? dataProcessingVersion) => new()
    {
        CustomerLicenseVersion = "0.1",
        DataProcessingVersion = dataProcessingVersion,
        Path = AgreementAcceptancePaths.SignIn,
        SignedUpAs = signedUpAs,
        AgeConfirmed = null,
    };
}

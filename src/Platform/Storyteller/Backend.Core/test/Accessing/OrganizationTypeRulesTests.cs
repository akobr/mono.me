using _42.Platform.Storyteller.Accessing;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Accessing;

public class OrganizationTypeRulesTests
{
    // An account without a capacity accepted no agreement: it acts for a business, as at its sign-in.
    [Theory]
    [InlineData(null, null, "Commercial")]
    [InlineData(null, AgreementSignUps.Business, "Commercial")]
    [InlineData(null, AgreementSignUps.Consumer, "Personal")]
    [InlineData("Personal", null, "Personal")]
    [InlineData("Personal", AgreementSignUps.Business, "Personal")]
    [InlineData("Personal", AgreementSignUps.Consumer, "Personal")]
    [InlineData("Commercial", null, "Commercial")]
    [InlineData("Commercial", AgreementSignUps.Business, "Commercial")]
    public void ForNew_IsTheRequestedTypeOrTheOneOfTheCapacity(string? requested, string? signedUpAs, string expected)
    {
        OrganizationTypeRules.ForNew(requested, signedUpAs).ShouldBe(expected);
    }

    [Fact]
    public void ForNew_CommercialForAPrivatePerson_NeedsABusinessAccount()
    {
        Should.Throw<ConflictException>(() => OrganizationTypeRules.ForNew(OrganizationTypes.Commercial, AgreementSignUps.Consumer))
            .ErrorCode.ShouldBe(ErrorCodes.BusinessAccountRequired);
    }

    [Theory]
    [InlineData("")]
    [InlineData("personal")]
    [InlineData("Private")]
    public void ForNew_NoType_IsInvalid(string requested)
    {
        Should.Throw<InvalidInputException>(() => OrganizationTypeRules.ForNew(requested, null))
            .ErrorCode.ShouldBe(ErrorCodes.InvalidOrganizationType);
    }

    // Absent for an organization created before the types.
    [Theory]
    [InlineData(null, "Commercial")]
    [InlineData("Commercial", "Commercial")]
    [InlineData("Personal", "Personal")]
    public void Of_WithoutAStoredType_IsCommercial(string? stored, string expected)
    {
        OrganizationTypeRules.Of(stored).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "Commercial")]
    [InlineData("Personal", null)]
    [InlineData("Personal", "Personal")]
    public void EnsureSame_NoTypeOrTheOneItHas_Passes(string? stored, string? requested)
    {
        Should.NotThrow(() => OrganizationTypeRules.EnsureSame("acme", stored, requested));
    }

    [Theory]
    [InlineData(null, "Personal")]
    [InlineData("Personal", "Commercial")]
    [InlineData("Personal", "Private")]
    public void EnsureSame_AnotherType_IsInvalid(string? stored, string requested)
    {
        Should.Throw<InvalidInputException>(() => OrganizationTypeRules.EnsureSame("acme", stored, requested))
            .ErrorCode.ShouldBe(ErrorCodes.InvalidOrganizationType);
    }

    // usg.42.storyteller of 42dotnet.main is the platform's own usage, and the usages next to it are the plans.
    [Fact]
    public void TheNameOfThePlatform_IsReserved()
    {
        Should.Throw<InvalidInputException>(() => NameRules.EnsureOrganizationName("42")).ErrorCode.ShouldBe(ErrorCodes.InvalidName);
        Should.NotThrow(() => NameRules.EnsureOrganizationName("42dotnet"));
        Should.NotThrow(() => NameRules.EnsureProjectName("42"));
    }
}

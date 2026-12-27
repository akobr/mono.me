using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.Extensions.Configuration;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Features;

public class EnumListValidatorTests
{
    [Fact]
    public void Names_AreValid_InAnyCase()
    {
        Validate(("0", "Hsm"), ("1", "byok")).ShouldBeNull();
        Validate().ShouldBeNull();
    }

    // The binder would take the first and drop the second, so Byok would stay on.
    [Fact]
    public void ATypo_IsReportedWithItsSetting()
    {
        Validate(("0", "Hsm"), ("1", "Bjok")).ShouldBe("KeyValues:DisabledProtections:1 is 'Bjok', but only Public, Standard, Hsm, Byok, Hyok can be named there.");
    }

    [Theory]
    [InlineData("Hsm,Byok")]
    [InlineData("3")]
    [InlineData("")]
    public void WhatTheBinderReadsInItsOwnWay_IsReported(string value)
    {
        Validate(("0", value)).ShouldNotBeNull();
    }

    [Fact]
    public void OneValueInsteadOfAList_IsReported()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["MachineAuth:DisabledCredentialKinds"] = "Certificate" })
            .Build();

        new EnumListValidator<MachineAuthenticationOptions, MachineCredentialKind>(configuration.GetSection("MachineAuth:DisabledCredentialKinds"))
            .Validate(null, new MachineAuthenticationOptions())
            .FailureMessage.ShouldStartWith("MachineAuth:DisabledCredentialKinds is a list with a setting per name");
    }

    private static string? Validate(params (string Index, string Value)[] items)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(items.ToDictionary(item => $"KeyValues:DisabledProtections:{item.Index}", item => (string?)item.Value))
            .Build();

        return new EnumListValidator<KeyValueOptions, KeyValueProtection>(configuration.GetSection("KeyValues:DisabledProtections")).Validate(null, new KeyValueOptions()).FailureMessage;
    }
}

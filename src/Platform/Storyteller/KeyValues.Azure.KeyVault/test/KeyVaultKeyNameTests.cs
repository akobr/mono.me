using System;
using System.Security.Cryptography;
using System.Text;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Protection;
using FluentAssertions;
using Xunit;

namespace _42.Platform.Storyteller.KeyValues.Azure.KeyVault.UnitTests;

// The name of a project's key-encryption key: derived from the organization, the project and the project's instance, so
// a project created again under a purged name gets a new key (424-390); a project created before instances keeps its
// name.
public class KeyVaultKeyNameTests
{
    [Fact]
    public void GetKeyName_WithoutAnInstance_IsTheLegacyName()
    {
        var name = KeyVaultKeyProvider.GetKeyName("kek-", new KeyValueScope("acme", "billing", Instance: null));

        name.Should().Be($"kek-{Hash("acme/billing")}");
        name.Should().MatchRegex("^kek-[0-9a-f]{32}$");
        KeyVaultKeyProvider.GetKeyName("kek-", new KeyValueScope("acme", "billing", Instance: string.Empty)).Should().Be(name);
    }

    [Fact]
    public void GetKeyName_WithAnInstance_DiffersFromTheLegacyNameAndIsStable()
    {
        var legacy = KeyVaultKeyProvider.GetKeyName("kek-", new KeyValueScope("acme", "billing", Instance: null));
        var scope = new KeyValueScope("acme", "billing", "0a1b2c3d4e5f");

        var name = KeyVaultKeyProvider.GetKeyName("kek-", scope);

        name.Should().Be($"kek-{Hash("acme/billing/0a1b2c3d4e5f")}");
        name.Should().NotBe(legacy);
        name.Should().MatchRegex("^kek-[0-9a-f]{32}$");
        KeyVaultKeyProvider.GetKeyName("kek-", scope with { }).Should().Be(name);
    }

    [Fact]
    public void GetKeyName_AnotherInstanceOfTheSameProject_GetsAnotherName()
    {
        var first = KeyVaultKeyProvider.GetKeyName("kek-", new KeyValueScope("acme", "billing", "0a1b2c3d4e5f"));
        var second = KeyVaultKeyProvider.GetKeyName("kek-", new KeyValueScope("acme", "billing", "f5e4d3c2b1a0"));

        first.Should().NotBe(second);
    }

    [Fact]
    public void GetKeyName_KeepsThePrefixOfTheLevel()
    {
        KeyVaultKeyProvider.GetKeyName("hsm-", new KeyValueScope("acme", "billing", "0a1b2c3d4e5f"))
            .Should().Be($"hsm-{Hash("acme/billing/0a1b2c3d4e5f")}");
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..32];
}

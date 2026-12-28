using _42.Platform.Storyteller.Accessing;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests;

public class TokenExchangeOptionsTests
{
    private const string Section = "Auth:TokenExchange";
    private const string ApiClientId = "6c0f1a2e-1f43-4b0e-9a4d-2f5e8f0c9b11";
    private const string TenantId = "8a7b6c5d-4e3f-4a1b-8c9d-0e1f2a3b4c5d";
    private const string AuthKitIssuer = "https://api.workos.com/";
    private const string AuthKitDomain = "https://auth.example.com";
    private const string SecretHash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";
    private const string PublicBaseUrl = "https://storyteller.example.com/api";
    private const string WorkloadClientId = "3d2c1b0a-9f8e-4d7c-8b6a-5f4e3d2c1b0a";
    private const string EntraV1Issuer = $"https://sts.windows.net/{TenantId}/";
    private const string EntraV2Issuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    [Fact]
    public void AddUserAuthenticationOptions_WithoutTheSection_DisablesTheExchange()
    {
        var options = Resolve(EntraSettings());

        options.Enabled.ShouldBeFalse();
        options.AdditionalIssuers.ShouldBeEmpty();
        options.Actors.ShouldBeEmpty();
        options.DeniedClientIds.ShouldBeEmpty();
        options.TokenLifetimeMinutes.ShouldBe(10);
        options.MaxExchangesPerSubjectTokenPerMinute.ShouldBe(10);
        options.MaxActorTokenAgeMinutes.ShouldBe(1500);
    }

    [Fact]
    public void AddUserAuthenticationOptions_BindsTheActorsAndTheirDefaults()
    {
        var options = Resolve(EntraSettings(new Dictionary<string, string?>
        {
            [$"{Section}:Enabled"] = "true",
            [$"{Section}:TokenLifetimeMinutes"] = "15",
            [$"{Section}:MaxExchangesPerSubjectTokenPerMinute"] = "3",
            [$"{Section}:MaxActorTokenAgeMinutes"] = "60",
            [$"{Section}:Actors:0:Id"] = "mcp",
            [$"{Section}:Actors:0:Authentication:WorkloadIdentity:Issuer"] = EntraV1Issuer,
            [$"{Section}:Actors:0:Authentication:WorkloadIdentity:Subject"] = "managed-identity-oid",
            [$"{Section}:Actors:0:Authentication:WorkloadIdentity:Audience"] = "api://storyteller-token-exchange",
            [$"{Section}:Actors:0:SubjectAudiences:0"] = "https://mcp.example.com/mcp",
            [$"{Section}:Actors:0:AllowedClientIds:0"] = "vscode",
            [$"{Section}:Actors:0:TrustedClientIds:0"] = "https://claude.ai/oauth/mcp-oauth-client-metadata",
            [$"{Section}:Actors:0:UntrustedClientRestrictions:0"] = "ReadOnly",
            [$"{Section}:Actors:0:UntrustedClientRestrictions:1"] = "NoSecretReveal",
            [$"{Section}:DeniedClientIds:0"] = "https://chatgpt.com/oauth/client.json",
            [$"{Section}:Actors:1:Id"] = "reviewer",
            [$"{Section}:Actors:1:Authentication:ClientAssertion:JwksUri"] = "https://reviewer.example.com/.well-known/jwks.json",
            [$"{Section}:Actors:1:SubjectAudiences:0"] = "https://reviewer.example.com",
            [$"{Section}:Actors:1:Scopes:0"] = "User.Impersonation",
            [$"{Section}:Actors:1:AllowSecrets"] = "true",
            ["MachineAuth:Federation:PublicBaseUrl"] = PublicBaseUrl,
        }));

        options.Enabled.ShouldBeTrue();
        options.TokenLifetimeMinutes.ShouldBe(15);
        options.MaxExchangesPerSubjectTokenPerMinute.ShouldBe(3);
        options.MaxActorTokenAgeMinutes.ShouldBe(60);
        options.Actors.Count.ShouldBe(2);

        var mcp = options.Actors[0];
        mcp.Id.ShouldBe("mcp");
        mcp.Authentication.WorkloadIdentity.ShouldNotBeNull().Subject.ShouldBe("managed-identity-oid");
        mcp.Authentication.ClientAssertion.ShouldBeNull();
        mcp.Authentication.ClientSecretHash.ShouldBeNull();
        mcp.SubjectAudiences.ShouldBe(["https://mcp.example.com/mcp"]);
        mcp.AllowedClientIds.ShouldBe(["vscode"]);
        mcp.TrustedClientIds.ShouldBe(["https://claude.ai/oauth/mcp-oauth-client-metadata"]);
        mcp.UntrustedClientRestrictions.ShouldBe([ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal]);
        mcp.GetScopes().ShouldBe([UserScopes.Impersonation]);
        mcp.GetRestrictions().ShouldBe([ActorRestrictions.NoSecretReveal]);
        options.DeniedClientIds.ShouldBe(["https://chatgpt.com/oauth/client.json"]);

        var reviewer = options.Actors[1];
        reviewer.Authentication.ClientAssertion.ShouldNotBeNull().JwksUri.ShouldBe("https://reviewer.example.com/.well-known/jwks.json");
        reviewer.Authentication.WorkloadIdentity.ShouldBeNull();
        reviewer.GetScopes().ShouldBe([UserScopes.Impersonation]);
        reviewer.GetRestrictions().ShouldBeEmpty();
        reviewer.TrustedClientIds.ShouldBeEmpty();
        reviewer.UntrustedClientRestrictions.ShouldBeEmpty();
    }

    // Binding appends to arrays, so a second registration must not bind the section again.
    [Fact]
    public void AddUserAuthenticationOptions_Twice_BindsTheArraysOnce()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(EntraSettings(new Dictionary<string, string?>
        {
            [$"{Section}:Actors:0:Id"] = "mcp",
            [$"{Section}:Actors:0:Authentication:ClientAssertion:JwksUri"] = "https://mcp.example.com/.well-known/jwks.json",
            [$"{Section}:Actors:0:SubjectAudiences:0"] = "https://mcp.example.com/mcp",
            [$"{Section}:Actors:0:Scopes:0"] = "User.Impersonation",
            [$"{Section}:Actors:0:Restrictions:0"] = "NoSecretReveal",
            [$"{Section}:Actors:0:TrustedClientIds:0"] = "vscode",
            [$"{Section}:Actors:0:UntrustedClientRestrictions:0"] = "ReadOnly",
            [$"{Section}:DeniedClientIds:0"] = "cursor",
            ["MachineAuth:Federation:PublicBaseUrl"] = PublicBaseUrl,
        })).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        services.AddFederationOptions(configuration);
        services.AddUserAuthenticationOptions(configuration);
        services.AddUserAuthenticationOptions(configuration);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<TokenExchangeOptions>>().Value;

        var actor = options.Actors.ShouldHaveSingleItem();
        actor.SubjectAudiences.ShouldBe(["https://mcp.example.com/mcp"]);
        actor.Scopes.ShouldBe([UserScopes.Impersonation]);
        actor.Restrictions.ShouldBe([ActorRestrictions.NoSecretReveal]);
        actor.TrustedClientIds.ShouldBe(["vscode"]);
        actor.UntrustedClientRestrictions.ShouldBe([ActorRestrictions.ReadOnly]);
        options.DeniedClientIds.ShouldBe(["cursor"]);
        services.Count(descriptor => descriptor.ServiceType == typeof(IValidateOptions<TokenExchangeOptions>)).ShouldBe(1);
    }

    [Fact]
    public async Task AddUserAuthenticationOptions_InvalidExchange_FailsWhenTheHostStarts()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Environment.EnvironmentName = Environments.Production;
        builder.Configuration.AddInMemoryCollection(EntraSettings(new Dictionary<string, string?>
        {
            [$"{Section}:Enabled"] = "true",
        }));
        builder.Services.AddUserAuthenticationOptions(builder.Configuration);
        using var host = builder.Build();

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        exception.Message.ShouldContain($"{Section}:Actors must list at least one actor");
    }

    [Fact]
    public void Validate_DefaultsAndAValidActor_Succeed()
    {
        Validate(new TokenExchangeOptions()).Succeeded.ShouldBeTrue();
        Validate(new TokenExchangeOptions { Enabled = true, Actors = [Actor()] }).Succeeded.ShouldBeTrue();
    }

    // Nothing to check against Auth:Provider: the user options are not read, so their validation does not run twice.
    [Fact]
    public void Validate_WithoutActorsOrIssuers_DoesNotReadTheUserOptions()
    {
        var validator = new TokenExchangeOptionsValidator(
            new TestHostEnvironment(),
            new ThrowingOptions<UserAuthenticationOptions>(),
            new ThrowingOptions<FederationOptions>());

        validator.Validate(null, new TokenExchangeOptions()).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Validate_EnabledWithoutActors_Fails()
    {
        var result = Validate(new TokenExchangeOptions { Enabled = true });

        result.Failures.ShouldBe([$"{Section}:Actors must list at least one actor when {Section}:Enabled is true."]);
    }

    [Fact]
    public void Validate_CollectsEveryFailure()
    {
        var result = Validate(new TokenExchangeOptions
        {
            Enabled = true,
            TokenLifetimeMinutes = 60,
            Actors = [Actor(actor => actor.Id = string.Empty), Actor(actor => actor.SubjectAudiences = [])],
        });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldNotBeNull();
        result.Failures.Count().ShouldBe(3);
        result.Failures.ShouldContain($"{Section}:Actors:0:Id is required.");
        result.Failures.ShouldContain(failure => failure.StartsWith($"{Section}:Actors:1:SubjectAudiences must list", StringComparison.Ordinal));
        result.Failures.ShouldContain(failure => failure.StartsWith($"{Section}:TokenLifetimeMinutes", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(15, true)]
    [InlineData(16, false)]
    public void Validate_TokenLifetime_IsFiveToFifteenMinutes(int minutes, bool valid)
    {
        Validate(new TokenExchangeOptions { TokenLifetimeMinutes = minutes }).Succeeded.ShouldBe(valid);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void Validate_ExchangesPerSubjectToken_AreOneToSixtyAMinute(int exchanges, bool valid)
    {
        Validate(new TokenExchangeOptions { MaxExchangesPerSubjectTokenPerMinute = exchanges }).Succeeded.ShouldBe(valid);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(1440, true)]
    [InlineData(1500, true)]
    [InlineData(1501, false)]
    public void Validate_ActorTokenAge_IsFiveMinutesTo25Hours(int minutes, bool valid)
    {
        Validate(new TokenExchangeOptions { MaxActorTokenAgeMinutes = minutes }).Succeeded.ShouldBe(valid);
    }

    [Theory]
    [InlineData("mcp", true)]
    [InlineData("mcp-server_1.0~a", true)]
    [InlineData(" ", false)]
    [InlineData("mcp server", false)]
    [InlineData("mcp/1", false)]
    [InlineData("mcp:1", false)]
    [InlineData("mcpé", false)]
    public void Validate_ActorId_IsUrlSafe(string id, bool valid)
    {
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.Id = id)] }).Succeeded.ShouldBe(valid);
    }

    [Fact]
    public void Validate_ActorId_IsAtMostSixtyFourCharacters()
    {
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.Id = new string('a', 64))] }).Succeeded.ShouldBeTrue();
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.Id = new string('a', 65))] }).Succeeded.ShouldBeFalse();
    }

    [Fact]
    public void Validate_ActorIds_AreUniqueIgnoringCase()
    {
        var result = Validate(new TokenExchangeOptions { Actors = [Actor(), Actor(actor => actor.Id = "MCP")] });

        result.Failures.ShouldBe([$"{Section}:Actors:1:Id 'MCP' is not unique; actor ids are compared ignoring case."]);
    }

    // A token issued for the restricted actor must not be exchangeable by a less restricted one. Audiences are compared
    // as IsIssuedToAnActor compares them.
    [Fact]
    public void Validate_ActorsSharingAnAudience_WithOtherSecretPolicies_Fail()
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(),
                Actor(actor =>
                {
                    actor.Id = "ops";
                    actor.SubjectAudiences = ["HTTPS://MCP.EXAMPLE.COM/MCP/"];
                    actor.AllowSecrets = true;
                }),
            ],
        });

        result.Failures.ShouldBe(
        [
            $"{Section}:Actors:1:SubjectAudiences names 'HTTPS://MCP.EXAMPLE.COM/MCP', which {Section}:Actors:0 ('mcp') also lists with other Restrictions, AllowSecrets, Scopes or client lists; a token issued for one actor could be exchanged by the other.",
        ]);
    }

    [Fact]
    public void Validate_ActorsSharingAnAudience_WithOtherScopes_Fail()
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(actor => actor.SubjectAudiences = ["https://other.example.com", "https://mcp.example.com/mcp"]),
                Actor(actor =>
                {
                    actor.Id = "ops";
                    actor.SubjectAudiences = [" https://mcp.example.com/mcp/ "];
                    actor.Scopes = [UserScopes.Impersonation, "Annotation.Read"];
                }),
            ],
        });

        result.Failures.ShouldBe(
        [
            $"{Section}:Actors:1:SubjectAudiences names 'https://mcp.example.com/mcp', which {Section}:Actors:0 ('mcp') also lists with other Restrictions, AllowSecrets, Scopes or client lists; a token issued for one actor could be exchanged by the other.",
        ]);
    }

    // The client lists decide the restrictions per client, so they are part of the policy: a client trusted by one actor
    // would else lift the restrictions of the untrusted clients of the other.
    [Theory]
    [InlineData(nameof(TokenExchangeActorOptions.AllowedClientIds))]
    [InlineData(nameof(TokenExchangeActorOptions.TrustedClientIds))]
    [InlineData(nameof(TokenExchangeActorOptions.UntrustedClientRestrictions))]
    public void Validate_ActorsSharingAnAudience_WithOtherClientLists_Fail(string list)
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(),
                Actor(actor =>
                {
                    actor.Id = "ops";

                    switch (list)
                    {
                        case nameof(TokenExchangeActorOptions.AllowedClientIds):
                            actor.AllowedClientIds = ["vscode"];
                            break;
                        case nameof(TokenExchangeActorOptions.TrustedClientIds):
                            actor.TrustedClientIds = ["vscode"];
                            break;
                        default:
                            actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnly];
                            break;
                    }
                }),
            ],
        });

        result.Failures.ShouldBe(
        [
            $"{Section}:Actors:1:SubjectAudiences names 'https://mcp.example.com/mcp', which {Section}:Actors:0 ('mcp') also lists with other Restrictions, AllowSecrets, Scopes or client lists; a token issued for one actor could be exchanged by the other.",
        ]);
    }

    // As sets of trimmed entries, compared exactly: the order, repeats and stray spaces do not count, the case does.
    [Fact]
    public void Validate_ActorsSharingAnAudience_CompareTheClientListsAsTrimmedSets()
    {
        var same = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(actor =>
                {
                    actor.AllowedClientIds = ["vscode", "https://claude.ai/oauth/mcp-oauth-client-metadata"];
                    actor.TrustedClientIds = ["https://claude.ai/oauth/mcp-oauth-client-metadata"];
                    actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal];
                }),
                Actor(actor =>
                {
                    actor.Id = "mcp-staging";
                    actor.AllowedClientIds = [" https://claude.ai/oauth/mcp-oauth-client-metadata ", "vscode", "vscode"];
                    actor.TrustedClientIds = ["https://claude.ai/oauth/mcp-oauth-client-metadata "];
                    actor.UntrustedClientRestrictions = [ActorRestrictions.NoSecretReveal, ActorRestrictions.ReadOnly];
                }),
            ],
        });
        var otherCase = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(actor => actor.TrustedClientIds = ["claude-code"]),
                Actor(actor =>
                {
                    actor.Id = "mcp-staging";
                    actor.TrustedClientIds = ["Claude-Code"];
                }),
            ],
        });

        same.Succeeded.ShouldBeTrue();
        otherCase.Succeeded.ShouldBeFalse();
    }

    // The deny list is exchange-wide, so an emergency entry never makes the policies of two actors differ.
    [Fact]
    public void Validate_ActorsSharingAnAudience_WithDeniedClients_Succeed()
    {
        var result = Validate(new TokenExchangeOptions
        {
            DeniedClientIds = ["https://chatgpt.com/oauth/client.json"],
            Actors = [Actor(), Actor(actor => actor.Id = "mcp-staging")],
        });

        result.Succeeded.ShouldBeTrue();
    }

    // One server with two workload identities (or a staging and a production one) shares a resource and a policy.
    [Fact]
    public void Validate_ActorsSharingAnAudience_WithTheSamePolicy_Succeed()
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(actor => actor.Restrictions = [ActorRestrictions.NoSecretReveal]),
                Actor(actor =>
                {
                    actor.Id = "mcp-staging";
                    actor.SubjectAudiences = ["https://mcp.example.com/mcp/", "https://mcp.example.com/mcp"];
                    actor.Scopes = [UserScopes.Impersonation];
                }),
            ],
        });

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Validate_ActorWithoutAnAuthenticationMethod_Fails()
    {
        var result = Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.Authentication = new ActorAuthenticationOptions())] });

        result.Failures.ShouldBe([$"{Section}:Actors:0:Authentication must set exactly one of WorkloadIdentity, ClientAssertion and ClientSecretHash."]);
    }

    [Fact]
    public void Validate_ActorWithTwoAuthenticationMethods_Fails()
    {
        var result = Validate(
            new TokenExchangeOptions
            {
                Actors = [Actor(actor => actor.Authentication.ClientAssertion = new ActorClientAssertionOptions { JwksUri = "https://mcp.example.com/jwks" })],
            });

        result.Failures.ShouldBe([$"{Section}:Actors:0:Authentication must set exactly one of WorkloadIdentity, ClientAssertion and ClientSecretHash."]);
    }

    [Fact]
    public void Validate_WorkloadIdentity_NeedsAnHttpsIssuerASubjectAndAnAudience()
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(actor => actor.Authentication.WorkloadIdentity = new ActorWorkloadIdentityOptions
                {
                    Issuer = "http://login.microsoftonline.com/tenant/v2.0",
                    Subject = " ",
                    Audience = string.Empty,
                    JwksUri = "http://login.microsoftonline.com/tenant/discovery/v2.0/keys",
                }),
            ],
        });

        result.Failures.ShouldBe(
        [
            $"{Section}:Actors:0:Authentication:WorkloadIdentity:Issuer must be an absolute HTTPS URL.",
            $"{Section}:Actors:0:Authentication:WorkloadIdentity:Subject is required.",
            $"{Section}:Actors:0:Authentication:WorkloadIdentity:Audience is required.",
            $"{Section}:Actors:0:Authentication:WorkloadIdentity:JwksUri must be an absolute HTTPS URL when set.",
        ]);
    }

    // A token for one of them is a credential of another service, and a holder of it could present it here as well.
    [Theory]
    [InlineData("api://AzureADTokenExchange")]
    [InlineData("API://azureadtokenexchange/")]
    [InlineData(" api://AzureADTokenExchange ")]
    [InlineData("https://management.azure.com/")]
    [InlineData("https://vault.azure.net")]
    [InlineData("sts.amazonaws.com")]
    [InlineData("https://kubernetes.default.svc")]
    [InlineData("https://github.com/contoso")]
    public void Validate_WorkloadIdentity_ForeignAudience_Fails(string audience)
    {
        var result = Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.Authentication.WorkloadIdentity!.Audience = audience)] });

        result.Failures.ShouldBe(
        [
            $"{Section}:Actors:0:Authentication:WorkloadIdentity:Audience {audience} belongs to another service: a token for it is a credential there. Use an audience only Storyteller accepts, for example api://storyteller-token-exchange.",
        ]);
    }

    // Entra v1 tokens (the default) carry the requested App ID URI as aud; v2 tokens always the app's client id.
    [Theory]
    [InlineData(EntraV1Issuer, "api://storyteller-token-exchange")]
    [InlineData(EntraV1Issuer, WorkloadClientId)]
    [InlineData(EntraV2Issuer, WorkloadClientId)]
    [InlineData("https://token.actions.githubusercontent.com", "api://storyteller-token-exchange")]
    public void Validate_WorkloadIdentity_MatchingEntraIssuerAndAudience_Succeeds(string issuer, string audience)
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(actor =>
                {
                    actor.Authentication.WorkloadIdentity!.Issuer = issuer;
                    actor.Authentication.WorkloadIdentity.Audience = audience;
                }),
            ],
        });

        result.Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(EntraV2Issuer)]
    [InlineData($"HTTPS://LOGIN.MICROSOFTONLINE.COM/{TenantId}/v2.0/")]
    public void Validate_WorkloadIdentity_EntraV2IssuerWithAnAppIdUri_Fails(string issuer)
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors = [Actor(actor => actor.Authentication.WorkloadIdentity!.Issuer = issuer)],
        });

        result.Failures.ShouldBe(
        [
            $"{Section}:Actors:0:Authentication:WorkloadIdentity:Audience must be the app's client id with the Entra v2 issuer {issuer}: Entra v2 tokens carry the app's client id as aud. Pair an App ID URI such as api://storyteller-token-exchange with the v1 issuer https://sts.windows.net/{{tid}}/.",
        ]);
    }

    [Fact]
    public void Validate_WorkloadIdentity_AcceptsAnHttpsJwksUri()
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors = [Actor(actor => actor.Authentication.WorkloadIdentity!.JwksUri = "https://token.actions.githubusercontent.com/.well-known/jwks")],
        });

        result.Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("https://mcp.example.com/.well-known/jwks.json", true)]
    [InlineData("http://mcp.example.com/.well-known/jwks.json", false)]
    [InlineData("/.well-known/jwks.json", false)]
    [InlineData("", false)]
    public void Validate_ClientAssertion_NeedsAnHttpsJwksUri(string jwksUri, bool valid)
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(actor => actor.Authentication = new ActorAuthenticationOptions
                {
                    ClientAssertion = new ActorClientAssertionOptions { JwksUri = jwksUri },
                }),
            ],
        });

        result.Succeeded.ShouldBe(valid);
    }

    // The metadata publishes the token endpoint as the aud of client assertions; only PublicBaseUrl names it. Checked
    // also while the exchange is off.
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(true, " ")]
    public void Validate_ClientAssertion_NeedsPublicBaseUrl(bool enabled, string? publicBaseUrl)
    {
        var result = Validate(
            new TokenExchangeOptions { Enabled = enabled, Actors = [AssertionActor()] },
            federation: new FederationOptions { PublicBaseUrl = publicBaseUrl });

        result.Failures.ShouldBe(
        [
            $"{Section}:Actors:0:Authentication:ClientAssertion needs MachineAuth:Federation:PublicBaseUrl: a client assertion's aud names the token endpoint the metadata publishes, or MachineAuth:Federation:Issuer.",
        ]);
    }

    [Fact]
    public void Validate_ClientAssertion_WithPublicBaseUrl_Succeeds()
    {
        var result = Validate(
            new TokenExchangeOptions { Enabled = true, Actors = [AssertionActor()] },
            federation: new FederationOptions { PublicBaseUrl = PublicBaseUrl });

        result.Succeeded.ShouldBeTrue();
    }

    // Workload identity and client secret actors never resolve the federation options.
    [Fact]
    public void Validate_ActorsWithoutAClientAssertion_DoNotReadTheFederationOptions()
    {
        var validator = new TokenExchangeOptionsValidator(
            new TestHostEnvironment(Environments.Development),
            Options.Create(EntraUser()),
            new ThrowingOptions<FederationOptions>());

        validator.Validate(null, new TokenExchangeOptions { Enabled = true, Actors = [Actor(), SecretActor(SecretHash, "dev")] })
            .Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Validate_ClientSecretHash_IsAcceptedInDevelopment()
    {
        var options = new TokenExchangeOptions { Actors = [SecretActor(SecretHash)] };

        Validate(options, Environments.Development).Succeeded.ShouldBeTrue();
        Validate(new TokenExchangeOptions { Actors = [SecretActor(SecretHash.ToUpperInvariant())] }, Environments.Development).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Validate_ClientSecretHash_IsRefusedOutsideDevelopment(string environment)
    {
        var result = Validate(new TokenExchangeOptions { Actors = [SecretActor(SecretHash)] }, environment);

        result.Failures.ShouldBe([$"{Section}:Actors:0:Authentication:ClientSecretHash is accepted in the Development environment only; use WorkloadIdentity or ClientAssertion."]);
    }

    [Theory]
    [InlineData("s3cr3t")]
    [InlineData("9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a0")]
    [InlineData("9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08a")]
    [InlineData("zf86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08")]
    public void Validate_ClientSecretHash_IsAHexSha256(string hash)
    {
        var result = Validate(new TokenExchangeOptions { Actors = [SecretActor(hash)] }, Environments.Development);

        result.Failures.ShouldBe([$"{Section}:Actors:0:Authentication:ClientSecretHash must be the hex SHA-256 hash of the secret (64 hex digits)."]);
    }

    [Fact]
    public void Validate_SubjectAudiences_AreRequiredAndNotBlank()
    {
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = [])] })
            .Failures.ShouldBe([$"{Section}:Actors:0:SubjectAudiences must list at least one audience (the actor's resource URL)."]);
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = ["https://mcp.example.com/mcp", " "])] })
            .Failures.ShouldBe([$"{Section}:Actors:0:SubjectAudiences entries must not be blank."]);
    }

    // A token issued for the API is not exchangeable, and the API keeps accepting its own users' tokens.
    [Theory]
    [InlineData($"api://{ApiClientId}")]
    [InlineData(ApiClientId)]
    [InlineData("API://6C0F1A2E-1F43-4B0E-9A4D-2F5E8F0C9B11")]
    [InlineData($"api://{ApiClientId}/")]
    [InlineData($"{ApiClientId}/")]
    public void Validate_SubjectAudiences_DoNotNameTheEntraApi(string audience)
    {
        var result = Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = [audience])] });

        result.Failures.ShouldBe([$"{Section}:Actors:0:SubjectAudiences must not name the API's own audience '{audience}'."]);
    }

    [Fact]
    public void Validate_SubjectAudiences_DoNotNameTheAuthKitOrKeycloakApiAudience()
    {
        var authKit = AuthKitUser();
        authKit.AuthKit.Audience = "https://storyteller.example.com";
        var keycloak = new UserAuthenticationOptions
        {
            Provider = IdentityProviderKind.Keycloak,
            Keycloak = new KeycloakUserOptions { Issuer = "https://keycloak.example.com/realms/storyteller", Audience = "storyteller-api" },
        };

        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = ["https://storyteller.example.com"])] }, user: authKit)
            .Succeeded.ShouldBeFalse();
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = ["storyteller-api"])] }, user: keycloak)
            .Succeeded.ShouldBeFalse();
        Validate(new TokenExchangeOptions { Actors = [Actor()] }, user: keycloak).Succeeded.ShouldBeTrue();

        // The token handlers ignore a trailing '/' when they match aud, so the check does too, on both sides.
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = ["https://storyteller.example.com/"])] }, user: authKit)
            .Failures.ShouldBe([$"{Section}:Actors:0:SubjectAudiences must not name the API's own audience 'https://storyteller.example.com/'."]);
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = ["storyteller-api/"])] }, user: keycloak)
            .Succeeded.ShouldBeFalse();
        keycloak.Keycloak.Audience = "https://keycloak-api.example.com/";
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = ["https://keycloak-api.example.com"])] }, user: keycloak)
            .Succeeded.ShouldBeFalse();
    }

    // Every audience of Auth:AuthKit:Audiences is the API's own, and so is the single Audience while the list overrides it
    // (the deployment keeps it, and it is the JWT template's audience of every application). Compared as above.
    [Theory]
    [InlineData("client_2s")]
    [InlineData("CLIENT_2S")]
    [InlineData("https://2s.42for.net/app")]
    [InlineData("https://2S.42for.net/app/")]
    [InlineData("https://2s.42for.net")]
    [InlineData("https://2s.42for.net/")]
    public void Validate_SubjectAudiences_DoNotNameAnAuthKitAudience(string audience)
    {
        var authKit = AuthKitUser();
        authKit.AuthKit.Audience = "https://2s.42for.net";
        authKit.AuthKit.Audiences = ["client_2s", " https://2s.42for.net/app "];

        var result = Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = [audience])] }, user: authKit);

        result.Failures.ShouldBe([$"{Section}:Actors:0:SubjectAudiences must not name the API's own audience '{audience}'."]);
    }

    [Fact]
    public void Validate_SubjectAudiences_OtherThanTheAuthKitAudiences_Pass()
    {
        var authKit = AuthKitUser();
        authKit.AuthKit.Audience = "https://2s.42for.net";
        authKit.AuthKit.Audiences = ["client_2s"];

        Validate(new TokenExchangeOptions { Actors = [Actor()] }, user: authKit).Succeeded.ShouldBeTrue();
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.SubjectAudiences = ["https://2s.42for.net/mcp"])] }, user: authKit)
            .Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Validate_AllowedClientIds_AreOptionalButNotBlank()
    {
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.AllowedClientIds = [])] }).Succeeded.ShouldBeTrue();
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.AllowedClientIds = ["vscode", string.Empty])] })
            .Failures.ShouldBe([$"{Section}:Actors:0:AllowedClientIds entries must not be blank."]);
    }

    // Exchange-wide, and checked also while the exchange is off.
    [Fact]
    public void Validate_DeniedClientIds_AreOptionalButNotBlank()
    {
        Validate(new TokenExchangeOptions { DeniedClientIds = ["https://chatgpt.com/oauth/client.json"] }).Succeeded.ShouldBeTrue();
        Validate(new TokenExchangeOptions { DeniedClientIds = ["cursor", " "] })
            .Failures.ShouldBe([$"{Section}:DeniedClientIds entries must not be blank."]);
    }

    [Fact]
    public void Validate_TrustedClientIds_AreOptionalButNotBlank()
    {
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.TrustedClientIds = ["vscode"])] }).Succeeded.ShouldBeTrue();
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.TrustedClientIds = ["vscode", string.Empty])] })
            .Failures.ShouldBe([$"{Section}:Actors:0:TrustedClientIds entries must not be blank."]);
    }

    [Fact]
    public void Validate_UntrustedClientRestrictions_AreKnown()
    {
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal])] })
            .Succeeded.ShouldBeTrue();
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnly, "readonly", "NoWrites"])] })
            .Failures.ShouldBe(
            [
                $"{Section}:Actors:0:UntrustedClientRestrictions names 'readonly', which is not one of NoSecretReveal, ReadOnly, ReadOnlyWithoutConsent.",
                $"{Section}:Actors:0:UntrustedClientRestrictions names 'NoWrites', which is not one of NoSecretReveal, ReadOnly, ReadOnlyWithoutConsent.",
            ]);
    }

    // Overlaps and lists without effect only warn at start (TokenExchangeActorNotice): a failed start takes the API down.
    [Fact]
    public void Validate_OverlappingClientLists_Succeed()
    {
        var result = Validate(new TokenExchangeOptions
        {
            DeniedClientIds = ["vscode"],
            Actors =
            [
                Actor(actor =>
                {
                    actor.AllowedClientIds = ["vscode"];
                    actor.TrustedClientIds = ["vscode", "cursor"];
                }),
            ],
        });

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Validate_Scopes_ContainUserImpersonation()
    {
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.Scopes = ["User.Impersonation", "Annotation.Read"])] })
            .Succeeded.ShouldBeTrue();
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.Scopes = ["Annotation.Read"])] })
            .Failures.ShouldBe([$"{Section}:Actors:0:Scopes must contain User.Impersonation."]);
    }

    [Fact]
    public void Validate_Scopes_AreStorytellerScopes()
    {
        var result = Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.Scopes = ["User.Impersonation", "user.impersonation", " "])] });

        result.Failures.ShouldBe(
        [
            $"{Section}:Actors:0:Scopes entries must not be blank.",
            $"{Section}:Actors:0:Scopes names 'user.impersonation', which is not a Storyteller scope.",
        ]);
    }

    [Theory]
    [InlineData("NoSecretReveal", true)]
    [InlineData("ReadOnly", true)]
    [InlineData("noSecretReveal", false)]
    [InlineData("Readonly", false)]
    [InlineData("NoWrites", false)]
    public void Validate_Restrictions_AreKnown(string restriction, bool valid)
    {
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.Restrictions = [restriction])] }).Succeeded.ShouldBe(valid);
    }

    [Fact]
    public void Validate_AllowSecretsWithAnExplicitNoSecretReveal_Fails()
    {
        var result = Validate(new TokenExchangeOptions
        {
            Actors =
            [
                Actor(actor =>
                {
                    actor.AllowSecrets = true;
                    actor.Restrictions = [ActorRestrictions.NoSecretReveal];
                }),
            ],
        });

        result.Failures.ShouldBe([$"{Section}:Actors:0:AllowSecrets is true while {Section}:Actors:0:Restrictions names NoSecretReveal; set one of them."]);
    }

    // A write consent (424-335) is for an app nobody vetted, so it never comes with secrets.
    [Fact]
    public void Validate_WriteConsents_NeedNoSecretReveal()
    {
        ValidateConsents(actor => actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnlyWithoutConsent]).Succeeded.ShouldBeTrue();
        ValidateConsents(actor => actor.Restrictions = [ActorRestrictions.ReadOnlyWithoutConsent]).Succeeded.ShouldBeTrue();
        ValidateConsents(actor =>
        {
            actor.AllowSecrets = true;
            actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnlyWithoutConsent, ActorRestrictions.NoSecretReveal];
        }).Succeeded.ShouldBeTrue();

        ValidateConsents(actor =>
        {
            actor.AllowSecrets = true;
            actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnlyWithoutConsent];
        }).Failures.ShouldBe([$"{Section}:Actors:0:UntrustedClientRestrictions names ReadOnlyWithoutConsent, which needs NoSecretReveal next to it."]);
        ValidateConsents(actor =>
        {
            actor.AllowSecrets = true;
            actor.Restrictions = [ActorRestrictions.ReadOnlyWithoutConsent];
        }).Failures.ShouldBe([$"{Section}:Actors:0:Restrictions names ReadOnlyWithoutConsent, which needs NoSecretReveal: turn {Section}:Actors:0:AllowSecrets off."]);
    }

    // The admin UI, the only place to give a consent, signs in with AuthKit.
    [Fact]
    public void Validate_WriteConsents_NeedAuthKit()
    {
        Validate(new TokenExchangeOptions { Actors = [Actor(actor => actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnlyWithoutConsent])] })
            .Failures.ShouldHaveSingleItem().ShouldContain("needs Auth:Provider AuthKit");
    }

    // The tokens of the apps come from the AuthKit domain. It must be an issuer only the exchange accepts, or an app's token
    // could pass as a direct call and approve its own consent (424-313).
    [Theory]
    [InlineData(AuthKitDomain, AuthKitDomain, true)]
    [InlineData(AuthKitDomain + "/", AuthKitDomain, true)]
    [InlineData("", AuthKitDomain, false)]
    [InlineData("https://other.authkit.app", AuthKitDomain, false)]
    [InlineData(AuthKitDomain, null, false)]
    [InlineData(AuthKitIssuer, null, false)]
    public void Validate_WriteConsents_NeedAnIssuerOfTheirOwnForTheApps(string authKitDomain, string? additionalIssuer, bool valid)
    {
        var user = AuthKitUser();
        user.AuthKit.AuthKitDomain = authKitDomain;
        var options = new TokenExchangeOptions
        {
            AdditionalIssuers = additionalIssuer is null ? [] : [Issuer(additionalIssuer)],
            Actors = [Actor(actor => actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnlyWithoutConsent])],
        };

        var result = Validate(options, user: user);

        result.Succeeded.ShouldBe(valid);

        if (!valid)
        {
            result.Failures!.ShouldHaveSingleItem().ShouldContain("could pass as a direct call and approve its own write consent");
        }

        // one issuer is normal in Development, and without the restriction nothing depends on it
        Validate(options, "Development", user).Succeeded.ShouldBeTrue();
        options.Actors[0].UntrustedClientRestrictions = [ActorRestrictions.ReadOnly];
        Validate(options, user: user).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Validate_AdditionalIssuers_ApplyToAuthKitOnly()
    {
        var options = new TokenExchangeOptions { AdditionalIssuers = [Issuer()] };

        Validate(options, user: AuthKitUser()).Succeeded.ShouldBeTrue();
        Validate(options).Failures.ShouldBe([$"{Section}:AdditionalIssuers applies to AuthKit only (Auth:Provider is EntraId)."]);
    }

    [Theory]
    [InlineData(AuthKitIssuer)]
    [InlineData("https://api.workos.com")]
    [InlineData("https://API.workos.com/")]
    public void Validate_AdditionalIssuer_DiffersFromTheAuthKitIssuer(string issuer)
    {
        var result = Validate(new TokenExchangeOptions { AdditionalIssuers = [Issuer(issuer)] }, user: AuthKitUser());

        result.Failures.ShouldBe([$"{Section}:AdditionalIssuers:0:Issuer must differ from Auth:AuthKit:Issuer."]);
    }

    [Fact]
    public void Validate_AdditionalIssuers_AreHttpsAndListedOnce()
    {
        var result = Validate(
            new TokenExchangeOptions
            {
                AdditionalIssuers =
                [
                    Issuer(),
                    Issuer($"{AuthKitDomain}/"),
                    new TokenExchangeIssuerOptions { Issuer = "http://auth.example.org", JwksUri = "auth.example.org/oauth2/jwks" },
                ],
            },
            user: AuthKitUser());

        result.Failures.ShouldBe(
        [
            $"{Section}:AdditionalIssuers:1:Issuer is listed more than once.",
            $"{Section}:AdditionalIssuers:2:Issuer must be an absolute HTTPS URL.",
            $"{Section}:AdditionalIssuers:2:JwksUri must be an absolute HTTPS URL.",
        ]);
    }

    [Fact]
    public void GetScopes_ConfiguredScopes_ReplaceTheDefault()
    {
        Actor().GetScopes().ShouldBe([UserScopes.Impersonation]);
        Actor(actor => actor.Scopes = ["User.Impersonation", "Annotation.Read", "User.Impersonation"])
            .GetScopes().ShouldBe(["User.Impersonation", "Annotation.Read"]);
    }

    [Fact]
    public void GetRestrictions_AddNoSecretRevealUnlessSecretsAreAllowed()
    {
        Actor().GetRestrictions().ShouldBe([ActorRestrictions.NoSecretReveal]);
        Actor(actor => actor.Restrictions = [ActorRestrictions.NoSecretReveal]).GetRestrictions().ShouldBe([ActorRestrictions.NoSecretReveal]);
        Actor(actor => actor.AllowSecrets = true).GetRestrictions().ShouldBeEmpty();
    }

    // An untrusted client, a subject token without a client among them, gets UntrustedClientRestrictions on top of the
    // actor's own; a trusted one only the actor's, which trust never shortens.
    [Fact]
    public void GetRestrictions_OfAClient_AddTheUntrustedClientRestrictionsUnlessItIsTrusted()
    {
        var actor = Actor(actor =>
        {
            actor.TrustedClientIds = ["https://claude.ai/oauth/mcp-oauth-client-metadata"];
            actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal];
        });

        actor.GetRestrictions("https://claude.ai/oauth/mcp-oauth-client-metadata").ShouldBe([ActorRestrictions.NoSecretReveal]);
        actor.GetRestrictions("client_01JDCR").ShouldBe([ActorRestrictions.NoSecretReveal, ActorRestrictions.ReadOnly]);
        actor.GetRestrictions(null).ShouldBe([ActorRestrictions.NoSecretReveal, ActorRestrictions.ReadOnly]);

        var secrets = Actor(actor =>
        {
            actor.AllowSecrets = true;
            actor.Restrictions = [ActorRestrictions.ReadOnly];
            actor.TrustedClientIds = ["vscode"];
            actor.UntrustedClientRestrictions = [ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal];
        });

        secrets.GetRestrictions("vscode").ShouldBe([ActorRestrictions.ReadOnly]);
        secrets.GetRestrictions("cursor").ShouldBe([ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal]);
        Actor().GetRestrictions("cursor").ShouldBe([ActorRestrictions.NoSecretReveal]);
    }

    // Exact after trimming the entries: a case variant of a trusted id is another client (Keycloak lets a registrant pick
    // one, and URL paths are case-sensitive).
    [Theory]
    [InlineData("https://claude.ai/oauth/mcp-oauth-client-metadata", true)]
    [InlineData("vscode", true)]
    [InlineData("VSCode", false)]
    [InlineData("https://claude.ai/OAuth/mcp-oauth-client-metadata", false)]
    [InlineData("https://claude.ai/oauth/mcp-oauth-client-metadata/", false)]
    [InlineData(null, false)]
    public void IsTrustedClient_IsExactAfterTrimmingTheEntries(string? clientId, bool trusted)
    {
        var actor = Actor(actor => actor.TrustedClientIds = [" https://claude.ai/oauth/mcp-oauth-client-metadata", "vscode ", " "]);

        actor.IsTrustedClient(clientId).ShouldBe(trusted);
    }

    // Ignoring case after trimming the entries: a wider match is the safe direction for a deny list.
    [Theory]
    [InlineData("https://chatgpt.com/oauth/client.json", true)]
    [InlineData("HTTPS://ChatGPT.com/OAuth/Client.json", true)]
    [InlineData("CURSOR", true)]
    [InlineData("https://chatgpt.com/oauth/codex/client.json", false)]
    [InlineData(null, true)]
    public void IsDeniedClient_IgnoresCaseAfterTrimmingTheEntries(string? clientId, bool denied)
    {
        var options = new TokenExchangeOptions { DeniedClientIds = [" https://chatgpt.com/oauth/client.json ", "cursor", string.Empty] };

        options.IsDeniedClient(clientId).ShouldBe(denied);
        new TokenExchangeOptions().IsDeniedClient(clientId).ShouldBeFalse();
    }

    // A token for an actor's audience is for the exchange only, compared as the start check compares audiences.
    [Theory]
    [InlineData("https://mcp.example.com/mcp")]
    [InlineData("https://mcp.example.com/mcp/")]
    [InlineData("HTTPS://MCP.EXAMPLE.COM/MCP")]
    [InlineData(" https://mcp.example.com/mcp ")]
    [InlineData("6C0F1A2E-1F43-4B0E-9A4D-2F5E8F0C9B12")]
    public void IsIssuedToAnActor_AnAudienceOfAnActor_IsTrue(string audience)
    {
        var options = new TokenExchangeOptions
        {
            Actors =
            [
                new TokenExchangeActorOptions { Id = "other", SubjectAudiences = ["https://other.example.com"] },
                new TokenExchangeActorOptions { Id = "mcp", SubjectAudiences = ["https://mcp.example.com/mcp/", "6c0f1a2e-1f43-4b0e-9a4d-2f5e8f0c9b12"] },
            ],
        };

        options.IsIssuedToAnActor([$"api://{ApiClientId}", audience]).ShouldBeTrue();
    }

    [Theory]
    [InlineData("https://mcp.example.com/mcp/other")]
    [InlineData("https://mcp.example.com")]
    [InlineData("")]
    [InlineData("/")]
    public void IsIssuedToAnActor_AnotherAudience_IsFalse(string audience)
    {
        var options = new TokenExchangeOptions
        {
            Actors = [new TokenExchangeActorOptions { Id = "mcp", SubjectAudiences = ["https://mcp.example.com/mcp", " ", "/"] }],
        };

        options.IsIssuedToAnActor([audience]).ShouldBeFalse();
        new TokenExchangeOptions().IsIssuedToAnActor(["https://mcp.example.com/mcp"]).ShouldBeFalse();
    }

    // Whether the exchange is on or not: actors' tokens are never bearer tokens of the API.
    [Fact]
    public void IsIssuedToAnActor_WhileTheExchangeIsDisabled_IsTrue()
    {
        var options = new TokenExchangeOptions
        {
            Enabled = false,
            Actors = [new TokenExchangeActorOptions { Id = "mcp", SubjectAudiences = ["https://mcp.example.com/mcp"] }],
        };

        options.IsIssuedToAnActor(["https://mcp.example.com/mcp"]).ShouldBeTrue();
    }

    // A production deployment as the write consents need it: AuthKit, with its domain among the additional issuers.
    private static ValidateOptionsResult ValidateConsents(Action<TokenExchangeActorOptions> configure)
    {
        var user = AuthKitUser();
        user.AuthKit.AuthKitDomain = AuthKitDomain;
        return Validate(new TokenExchangeOptions { AdditionalIssuers = [Issuer(AuthKitDomain)], Actors = [Actor(configure)] }, user: user);
    }

    private static ValidateOptionsResult Validate(
        TokenExchangeOptions options,
        string environment = "Production",
        UserAuthenticationOptions? user = null,
        FederationOptions? federation = null)
    {
        var validator = new TokenExchangeOptionsValidator(
            new TestHostEnvironment(environment),
            Options.Create(user ?? EntraUser()),
            Options.Create(federation ?? new FederationOptions { PublicBaseUrl = PublicBaseUrl }));
        return validator.Validate(null, options);
    }

    private static TokenExchangeActorOptions Actor(Action<TokenExchangeActorOptions>? configure = null)
    {
        var actor = new TokenExchangeActorOptions
        {
            Id = "mcp",
            Authentication = new ActorAuthenticationOptions
            {
                WorkloadIdentity = new ActorWorkloadIdentityOptions
                {
                    Issuer = EntraV1Issuer,
                    Subject = "managed-identity-oid",
                    Audience = "api://storyteller-token-exchange",
                },
            },
            SubjectAudiences = ["https://mcp.example.com/mcp"],
        };

        configure?.Invoke(actor);
        return actor;
    }

    private static TokenExchangeActorOptions SecretActor(string hash, string id = "mcp")
    {
        return Actor(actor =>
        {
            actor.Id = id;
            actor.Authentication = new ActorAuthenticationOptions { ClientSecretHash = hash };
        });
    }

    private static TokenExchangeActorOptions AssertionActor()
    {
        return Actor(actor => actor.Authentication = new ActorAuthenticationOptions
        {
            ClientAssertion = new ActorClientAssertionOptions { JwksUri = "https://mcp.example.com/.well-known/jwks.json" },
        });
    }

    private static TokenExchangeIssuerOptions Issuer(string issuer = AuthKitDomain)
    {
        return new TokenExchangeIssuerOptions { Issuer = issuer, JwksUri = $"{AuthKitDomain}/oauth2/jwks" };
    }

    private static UserAuthenticationOptions EntraUser()
    {
        return new UserAuthenticationOptions { Provider = IdentityProviderKind.EntraId, ClientId = ApiClientId, TenantId = TenantId };
    }

    private static UserAuthenticationOptions AuthKitUser()
    {
        return new UserAuthenticationOptions
        {
            Provider = IdentityProviderKind.AuthKit,
            AuthKit = new AuthKitOptions { ClientId = "client_123", Issuer = AuthKitIssuer },
        };
    }

    private static Dictionary<string, string?> EntraSettings(Dictionary<string, string?>? settings = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Auth:Provider"] = "EntraId",
            ["Auth:ClientId"] = ApiClientId,
            ["Auth:TenantId"] = TenantId,
        };

        foreach (var (key, value) in settings ?? [])
        {
            values[key] = value;
        }

        return values;
    }

    private static TokenExchangeOptions Resolve(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        services.AddFederationOptions(configuration);
        services.AddUserAuthenticationOptions(configuration);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<TokenExchangeOptions>>().Value;
    }

    private sealed class ThrowingOptions<TOptions> : IOptions<TOptions>
        where TOptions : class
    {
        public TOptions Value => throw new InvalidOperationException($"The {typeof(TOptions).Name} were read.");
    }
}

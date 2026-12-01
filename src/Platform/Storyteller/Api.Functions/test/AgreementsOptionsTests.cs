using _42.Platform.Storyteller.Api.Agreements;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The settings of the agreements (section Legal): the two versions and the two URLs, all four or none, and the optional
// effective dates; anything else stops the start.
public class AgreementsOptionsTests
{
    private const string Version = "2026.11";
    private const string CustomerLicenseUrl = "https://legal.example.test/customer-license-agreement";
    private const string DataProcessingUrl = "https://legal.example.test/data-processing-agreement";
    private const string Date = "2026-12-30";
    private const string PrivacyPolicyUrl = "https://legal.example.test/privacy-policy";

    // Without the settings the deployment asks for no agreements; a blank setting is not set.
    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData("", "", "", "")]
    [InlineData(" ", null, "", "\t")]
    public void None_IsValidAndNotConfigured(string? customerLicenseVersion, string? customerLicenseUrl, string? dataProcessingVersion, string? dataProcessingUrl)
    {
        var options = Options(customerLicenseVersion, customerLicenseUrl, dataProcessingVersion, dataProcessingUrl);

        options.IsValid.ShouldBeTrue();
        options.IsConfigured.ShouldBeFalse();
        options.Matches(null, null).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(Date, null)]
    [InlineData(null, Date)]
    [InlineData(Date, "2027-01-15")]
    [InlineData("", " ")]
    public void AllFour_WithOrWithoutTheDates_AreValidAndConfigured(string? customerLicenseEffectiveFrom, string? dataProcessingEffectiveFrom)
    {
        var options = Options(customerLicenseEffectiveFrom: customerLicenseEffectiveFrom, dataProcessingEffectiveFrom: dataProcessingEffectiveFrom);

        options.IsValid.ShouldBeTrue();
        options.IsConfigured.ShouldBeTrue();
    }

    [Theory]
    [InlineData(Version, null, null, null)]
    [InlineData(null, CustomerLicenseUrl, null, null)]
    [InlineData(null, null, Version, null)]
    [InlineData(null, null, null, DataProcessingUrl)]
    [InlineData(Version, CustomerLicenseUrl, null, null)]
    [InlineData(Version, null, Version, null)]
    [InlineData(null, null, Version, DataProcessingUrl)]
    [InlineData(Version, CustomerLicenseUrl, Version, null)]
    [InlineData(Version, CustomerLicenseUrl, " ", DataProcessingUrl)]
    [InlineData(null, CustomerLicenseUrl, Version, DataProcessingUrl)]
    public void OneToThree_AreNotValid(string? customerLicenseVersion, string? customerLicenseUrl, string? dataProcessingVersion, string? dataProcessingUrl)
    {
        var options = Options(customerLicenseVersion, customerLicenseUrl, dataProcessingVersion, dataProcessingUrl);

        options.IsValid.ShouldBeFalse();
        options.IsConfigured.ShouldBeFalse();
    }

    // A date alone asks for nothing: a mistake, not a deployment without agreements.
    [Theory]
    [InlineData(Date, null)]
    [InlineData(null, Date)]
    public void ADateWithoutTheFour_IsNotValid(string? customerLicenseEffectiveFrom, string? dataProcessingEffectiveFrom)
    {
        var options = new AgreementsOptions { CustomerLicenseEffectiveFrom = customerLicenseEffectiveFrom, DataProcessingEffectiveFrom = dataProcessingEffectiveFrom };

        options.IsValid.ShouldBeFalse();
        options.IsConfigured.ShouldBeFalse();
    }

    [Theory]
    [InlineData("0.1")]
    [InlineData("1")]
    [InlineData("2026-11-30")]
    [InlineData("v1.0_rc-2")]
    [InlineData("A2345678901234567890123456789012")]
    public void AVersionInItsFormat_IsValid(string version)
    {
        Options(customerLicenseVersion: version).IsValid.ShouldBeTrue();
        Options(dataProcessingVersion: version).IsValid.ShouldBeTrue();
    }

    // Compared as written, so no white space around it; 1 to 32 characters, the first a letter or a digit.
    [Theory]
    [InlineData(" 0.1")]
    [InlineData("0.1 ")]
    [InlineData("0.1\n")]
    [InlineData(".1")]
    [InlineData("-1")]
    [InlineData("_1")]
    [InlineData("0,1")]
    [InlineData("0.1 beta")]
    [InlineData("0/1")]
    [InlineData("A23456789012345678901234567890123")]
    [InlineData("verze-č")]
    public void AVersionOutOfItsFormat_IsNotValid(string version)
    {
        Options(customerLicenseVersion: version).IsValid.ShouldBeFalse();
        Options(dataProcessingVersion: version).IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData("https://42for.software/legal/customer-license-agreement")]
    [InlineData("https://42for.software/legal/customer-license-agreement?version=0.1#section-2")]
    [InlineData("http://localhost:5173/legal/customer-license-agreement")]
    [InlineData("http://LOCALHOST/legal")]
    public void AnAbsoluteHttpsUrlOrHttpOnLocalhost_IsValid(string url)
    {
        Options(customerLicenseUrl: url).IsValid.ShouldBeTrue();
        Options(dataProcessingUrl: url).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("http://42for.software/legal/customer-license-agreement")]
    [InlineData("ftp://42for.software/legal/customer-license-agreement")]
    [InlineData("/legal/customer-license-agreement")]
    [InlineData("42for.software/legal/customer-license-agreement")]
    [InlineData(" https://42for.software/legal")]
    [InlineData("https://42for.software/legal ")]
    [InlineData("http://localhost.example.test/legal")]
    public void AnyOtherUrl_IsNotValid(string url)
    {
        Options(customerLicenseUrl: url).IsValid.ShouldBeFalse();
        Options(dataProcessingUrl: url).IsValid.ShouldBeFalse();
    }

    // The privacy policy is optional, a URL as the others, and only with the four: alone it asks for nothing.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("https://42for.software/legal/privacy-policy")]
    [InlineData("http://localhost:5173/legal/privacy-policy")]
    public void ThePrivacyPolicy_WithTheFour_IsValid(string? url)
    {
        var options = Options(privacyPolicyUrl: url);

        options.IsValid.ShouldBeTrue();
        options.IsConfigured.ShouldBeTrue();
    }

    [Theory]
    [InlineData("http://42for.software/legal/privacy-policy")]
    [InlineData("/legal/privacy-policy")]
    [InlineData(" https://42for.software/legal/privacy-policy")]
    [InlineData("https://42for.software/legal/privacy-policy ")]
    public void ThePrivacyPolicy_OutOfItsFormat_IsNotValid(string url)
    {
        Options(privacyPolicyUrl: url).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void ThePrivacyPolicyWithoutTheFour_IsNotValid()
    {
        var options = new AgreementsOptions { PrivacyPolicyUrl = "https://42for.software/legal/privacy-policy" };

        options.IsValid.ShouldBeFalse();
        options.IsConfigured.ShouldBeFalse();
    }

    // A private person accepts the CLA only: its version as written, whatever the DPA.
    [Theory]
    [InlineData("0.1", true)]
    [InlineData("0.2", false)]
    [InlineData("0.1 ", false)]
    [InlineData(null, false)]
    public void MatchesCustomerLicense_ComparesTheCustomerLicenseAsWritten(string? customerLicenseVersion, bool expected)
    {
        Options(customerLicenseVersion: "0.1", dataProcessingVersion: "0.2").MatchesCustomerLicense(customerLicenseVersion).ShouldBe(expected);
        new AgreementsOptions().MatchesCustomerLicense(customerLicenseVersion).ShouldBeFalse();
    }

    [Theory]
    [InlineData("2026-1-5")]
    [InlineData("2026-02-30")]
    [InlineData("30.11.2026")]
    [InlineData("2026-11-30T00:00:00")]
    [InlineData(" 2026-11-30")]
    [InlineData("20261130")]
    public void ADateOutOfItsFormat_IsNotValid(string date)
    {
        Options(customerLicenseEffectiveFrom: date).IsValid.ShouldBeFalse();
        Options(dataProcessingEffectiveFrom: date).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void TheDates_AreParsed()
    {
        var options = Options(customerLicenseEffectiveFrom: Date, dataProcessingEffectiveFrom: "2027-01-15");

        options.CustomerLicenseEffectiveFromDate.ShouldBe(new DateOnly(2026, 12, 30));
        options.DataProcessingEffectiveFromDate.ShouldBe(new DateOnly(2027, 1, 15));
        Options().CustomerLicenseEffectiveFromDate.ShouldBeNull();
        Options().DataProcessingEffectiveFromDate.ShouldBeNull();
    }

    // There is no order of versions: only the versions as written are current, each in its own place.
    [Theory]
    [InlineData("0.1", "0.2", true)]
    [InlineData("0.1", "0.1", false)]
    [InlineData("0.2", "0.1", false)]
    [InlineData("0.10", "0.2", false)]
    [InlineData("0.1 ", "0.2", false)]
    [InlineData(null, "0.2", false)]
    [InlineData("0.1", null, false)]
    [InlineData(null, null, false)]
    public void Matches_ComparesBothVersionsAsWritten(string? customerLicenseVersion, string? dataProcessingVersion, bool expected)
    {
        var options = Options(customerLicenseVersion: "0.1", dataProcessingVersion: "0.2");

        options.Matches(customerLicenseVersion, dataProcessingVersion).ShouldBe(expected);
    }

    [Fact]
    public void Matches_IsCaseSensitive()
    {
        var options = Options(customerLicenseVersion: "v1", dataProcessingVersion: "v2");

        options.Matches("v1", "v2").ShouldBeTrue();
        options.Matches("V1", "v2").ShouldBeFalse();
        options.Matches("v1", "V2").ShouldBeFalse();
    }

    // The section binds by its setting names; in the environment they are Legal__CustomerLicenseVersion and so on.
    [Fact]
    public void AddAgreements_BindsTheSection()
    {
        var configuration = Configuration(Version, CustomerLicenseUrl, Date, "0.1", DataProcessingUrl, "2027-01-15", PrivacyPolicyUrl);
        using var services = new ServiceCollection().AddAgreements(configuration).BuildServiceProvider();

        var options = services.GetRequiredService<IOptions<AgreementsOptions>>().Value;

        options.CustomerLicenseVersion.ShouldBe(Version);
        options.CustomerLicenseUrl.ShouldBe(CustomerLicenseUrl);
        options.CustomerLicenseEffectiveFrom.ShouldBe(Date);
        options.DataProcessingVersion.ShouldBe("0.1");
        options.DataProcessingUrl.ShouldBe(DataProcessingUrl);
        options.DataProcessingEffectiveFrom.ShouldBe("2027-01-15");
        options.PrivacyPolicyUrl.ShouldBe(PrivacyPolicyUrl);
        options.IsConfigured.ShouldBeTrue();
        services.GetRequiredService<IOptionsMonitor<AgreementsOptions>>().CurrentValue.Matches(Version, "0.1").ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, null, null, null, null, null)]
    [InlineData(Version, CustomerLicenseUrl, null, Version, DataProcessingUrl, null)]
    [InlineData(Version, CustomerLicenseUrl, Date, Version, DataProcessingUrl, Date)]
    public async Task AddAgreements_NoneOrAllFour_Starts(
        string? customerLicenseVersion,
        string? customerLicenseUrl,
        string? customerLicenseEffectiveFrom,
        string? dataProcessingVersion,
        string? dataProcessingUrl,
        string? dataProcessingEffectiveFrom)
    {
        var configuration = Configuration(customerLicenseVersion, customerLicenseUrl, customerLicenseEffectiveFrom, dataProcessingVersion, dataProcessingUrl, dataProcessingEffectiveFrom);
        using var host = new HostBuilder().ConfigureServices(services => services.AddAgreements(configuration)).Build();

        await host.StartAsync();
        await host.StopAsync();

        host.Services.GetRequiredService<IOptions<AgreementsOptions>>().Value.IsConfigured.ShouldBe(customerLicenseVersion is not null);
    }

    // The message names the seven settings and never a value.
    [Theory]
    [InlineData(Version, null, null, null, null, null, null)]
    [InlineData(Version, CustomerLicenseUrl, null, Version, null, null, null)]
    [InlineData(null, null, Date, null, null, null, null)]
    [InlineData(null, null, null, null, null, Date, null)]
    [InlineData(null, null, null, null, null, null, PrivacyPolicyUrl)]
    [InlineData("2026.11 ", CustomerLicenseUrl, null, Version, DataProcessingUrl, null, null)]
    [InlineData(Version, CustomerLicenseUrl, null, "2026/11", DataProcessingUrl, null, null)]
    [InlineData(Version, "http://legal.example.test/customer-license-agreement", null, Version, DataProcessingUrl, null, null)]
    [InlineData(Version, CustomerLicenseUrl, null, Version, "legal.example.test/data-processing-agreement", null, null)]
    [InlineData(Version, CustomerLicenseUrl, "2026-12-32", Version, DataProcessingUrl, null, null)]
    [InlineData(Version, CustomerLicenseUrl, null, Version, DataProcessingUrl, "30.12.2026", null)]
    [InlineData(Version, CustomerLicenseUrl, null, Version, DataProcessingUrl, null, "http://legal.example.test/privacy-policy")]
    public async Task AddAgreements_OneToThreeOrAValueOutOfItsFormat_StopsTheStart(
        string? customerLicenseVersion,
        string? customerLicenseUrl,
        string? customerLicenseEffectiveFrom,
        string? dataProcessingVersion,
        string? dataProcessingUrl,
        string? dataProcessingEffectiveFrom,
        string? privacyPolicyUrl)
    {
        var configuration = Configuration(customerLicenseVersion, customerLicenseUrl, customerLicenseEffectiveFrom, dataProcessingVersion, dataProcessingUrl, dataProcessingEffectiveFrom, privacyPolicyUrl);
        using var host = new HostBuilder().ConfigureServices(services => services.AddAgreements(configuration)).Build();

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        foreach (var setting in new[] { "CustomerLicenseVersion", "CustomerLicenseUrl", "CustomerLicenseEffectiveFrom", "DataProcessingVersion", "DataProcessingUrl", "DataProcessingEffectiveFrom", "PrivacyPolicyUrl" })
        {
            exception.Message.ShouldContain($"Legal:{setting}", Case.Sensitive);
        }

        exception.Message.ShouldContain("yyyy-MM-dd", Case.Sensitive);
        exception.Message.ShouldContain("white space", Case.Sensitive);

        foreach (var value in new[] { customerLicenseVersion, customerLicenseUrl, customerLicenseEffectiveFrom, dataProcessingVersion, dataProcessingUrl, dataProcessingEffectiveFrom, privacyPolicyUrl }.OfType<string>())
        {
            exception.Message.ShouldNotContain(value.Trim(), Case.Insensitive);
        }
    }

    private static AgreementsOptions Options(
        string? customerLicenseVersion = Version,
        string? customerLicenseUrl = CustomerLicenseUrl,
        string? dataProcessingVersion = Version,
        string? dataProcessingUrl = DataProcessingUrl,
        string? customerLicenseEffectiveFrom = null,
        string? dataProcessingEffectiveFrom = null,
        string? privacyPolicyUrl = null)
    {
        return new AgreementsOptions
        {
            CustomerLicenseVersion = customerLicenseVersion,
            CustomerLicenseUrl = customerLicenseUrl,
            CustomerLicenseEffectiveFrom = customerLicenseEffectiveFrom,
            DataProcessingVersion = dataProcessingVersion,
            DataProcessingUrl = dataProcessingUrl,
            DataProcessingEffectiveFrom = dataProcessingEffectiveFrom,
            PrivacyPolicyUrl = privacyPolicyUrl,
        };
    }

    private static IConfiguration Configuration(
        string? customerLicenseVersion,
        string? customerLicenseUrl,
        string? customerLicenseEffectiveFrom,
        string? dataProcessingVersion,
        string? dataProcessingUrl,
        string? dataProcessingEffectiveFrom,
        string? privacyPolicyUrl = null)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Legal:CustomerLicenseVersion"] = customerLicenseVersion,
                ["Legal:CustomerLicenseUrl"] = customerLicenseUrl,
                ["Legal:CustomerLicenseEffectiveFrom"] = customerLicenseEffectiveFrom,
                ["Legal:DataProcessingVersion"] = dataProcessingVersion,
                ["Legal:DataProcessingUrl"] = dataProcessingUrl,
                ["Legal:DataProcessingEffectiveFrom"] = dataProcessingEffectiveFrom,
                ["Legal:PrivacyPolicyUrl"] = privacyPolicyUrl,
            })
            .Build();
    }
}

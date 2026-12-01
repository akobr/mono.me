using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.V1.Models;

namespace _42.Platform.Storyteller.Api.Agreements;

// The check of what a client sends with an acceptance: whether the person signs up as a business or as a private person
// (CLA 1 and 2), the age, and the versions the client showed. Only the current versions are recorded: a business accepts
// the CLA and the DPA, a private person the CLA only. Missing versions are outdated versions, so an older client is
// refused with a message that names the current ones, not let through without a record. Only for a deployment that asks
// for the agreements: one that asks for none checks nothing.
internal static class AgreementSignUpCheck
{
    private const string SignUpIncompleteMessage = "Say whether the account signs up as a business or as a private person (SignedUpAs: Business or Consumer), and confirm that the person is at least 18 (AgeConfirmed: true).";
    private const string UnknownSignUpMessage = "SignedUpAs is Business or Consumer; leave it out to keep the account's own.";

    // The service says the same when it decides the refusal again on the account it replaces (CosmosAccessService).
    private const string BusinessToConsumerRefusedMessage = "A business account becomes a private person's only through the operator of the platform.";

    // Where an account is created (PostAccount, the join that creates the account): the answer and the age first (400
    // SignUpIncomplete), so an older client that sends only the versions gets the reason it can act on; then the versions
    // of the answer (409 AgreementVersionsOutdated). A private person's DPA version is not recorded.
    public static AgreementAcceptanceCreate SignUp(AgreementsOptions options, AgreementAcceptanceRequest? request, string path)
    {
        var signedUpAs = Known(request?.SignedUpAs);

        if (signedUpAs is null || request?.AgeConfirmed != true)
        {
            throw new InvalidInputException(SignUpIncompleteMessage, ErrorCodes.SignUpIncomplete);
        }

        return Versions(options, signedUpAs, request, path) with { AgeConfirmed = true };
    }

    // The acceptance of an existing account (POST v1/access/account/agreements). The capacity is the body's, else the
    // account's own, else Business: an account that never accepted (invited, seeded) acts for a business customer. A
    // business never becomes a private person here (409 BusinessToConsumerRefused); a private person who accepts as a
    // business switches (the path SwitchToBusiness). The age is not read: it was asked at the sign-up.
    public static AgreementAcceptanceCreate Accept(AgreementsOptions options, Account account, AgreementAcceptanceRequest request)
    {
        var isConsumer = account.SignedUpAs == AgreementSignUps.Consumer;
        var signedUpAs = request.SignedUpAs is null
            ? isConsumer ? AgreementSignUps.Consumer : AgreementSignUps.Business
            : Known(request.SignedUpAs) ?? throw new InvalidInputException(UnknownSignUpMessage, ErrorCodes.SignUpIncomplete);

        if (signedUpAs == AgreementSignUps.Consumer && !isConsumer)
        {
            throw new ConflictException(BusinessToConsumerRefusedMessage, ErrorCodes.BusinessToConsumerRefused);
        }

        var path = isConsumer && signedUpAs == AgreementSignUps.Business
            ? AgreementAcceptancePaths.SwitchToBusiness
            : AgreementAcceptancePaths.SignIn;
        return Versions(options, signedUpAs, request, path);
    }

    // Its own code, not Conflict: the join never tries it again, and the clients tell it from an existing organization.
    // The message names the current versions the capacity needs, so an older client prints something useful.
    private static ConflictException Outdated(AgreementsOptions options, string signedUpAs)
    {
        return new ConflictException(
            signedUpAs == AgreementSignUps.Consumer
                ? $"The agreements changed, or the request did not name them. The current one for a private person is the Customer License Agreement {options.CustomerLicenseVersion}: review it (GET v1/access/agreements) and send its version."
                : $"The agreements changed, or the request did not name them. The current ones are the Customer License Agreement {options.CustomerLicenseVersion} and the Data Processing Agreement {options.DataProcessingVersion}: review them (GET v1/access/agreements) and send their versions.",
            ErrorCodes.AgreementVersionsOutdated);
    }

    // The value of AgreementSignUps as written, or null.
    private static string? Known(string? signedUpAs)
    {
        return signedUpAs switch
        {
            AgreementSignUps.Business => AgreementSignUps.Business,
            AgreementSignUps.Consumer => AgreementSignUps.Consumer,
            _ => null,
        };
    }

    // The acceptance to record when the versions the capacity needs are the current ones: both for a business, the CLA
    // for a private person.
    private static AgreementAcceptanceCreate Versions(AgreementsOptions options, string signedUpAs, AgreementAcceptanceRequest request, string path)
    {
        var isConsumer = signedUpAs == AgreementSignUps.Consumer;
        var current = isConsumer
            ? options.MatchesCustomerLicense(request.CustomerLicenseVersion)
            : options.Matches(request.CustomerLicenseVersion, request.DataProcessingVersion);

        if (!current)
        {
            throw Outdated(options, signedUpAs);
        }

        return new AgreementAcceptanceCreate
        {
            CustomerLicenseVersion = options.CustomerLicenseVersion!,
            DataProcessingVersion = isConsumer ? null : options.DataProcessingVersion!,
            Path = path,
            SignedUpAs = signedUpAs,
            CustomerLicenseEffectiveFrom = options.CustomerLicenseEffectiveFromDate,
            DataProcessingEffectiveFrom = isConsumer ? null : options.DataProcessingEffectiveFromDate,
        };
    }
}

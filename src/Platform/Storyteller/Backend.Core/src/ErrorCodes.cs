namespace _42.Platform.Storyteller;

// Stable values of ErrorResponse.ErrorCode. Clients branch on them, so existing values never change.
public static class ErrorCodes
{
    public const string AccessDenied = "AccessDenied";
    public const string NotFound = "NotFound";
    public const string Conflict = "Conflict";
    public const string InvalidName = "InvalidName";
    public const string ViewExists = "ViewExists";

    // A JSON body larger than its route reads (413).
    public const string BodyTooLarge = "BodyTooLarge";

    // A machine restricted to an annotation addressed another annotation, or an operation of the whole project.
    public const string AnnotationRestricted = "AnnotationRestricted";

    // A token acts for the user through an actor (the MCP server) whose restrictions refuse the operation, such as
    // NoSecretReveal for a request of secret values; or through any actor, whatever its restrictions, for an operation that
    // needs the person's own sign-in: the delete, restore and purge of an organization, a project or a view, and the write
    // consents (403).
    public const string ActorRestricted = "ActorRestricted";

    // A token acts for the user through an actor for a client app that may only read (the restriction ReadOnly): every
    // change is refused, before the role checks (403), but those no actor may make, which answer ActorRestricted as for
    // every actor. Neither a new sign-in nor a role lifts it.
    public const string ActorReadOnly = "ActorReadOnly";

    // As ActorReadOnly, for a change the person can allow (the restriction ReadOnlyWithoutConsent): the client app has no
    // write consent of the person for this project, or it ended or was revoked (403). The app asks for one with
    // POST v1/access/account/write-consents.
    public const string WriteConsentRequired = "WriteConsentRequired";

    // As ActorReadOnly, for a change no write consent allows: an operation outside the consents, a permanent delete, a secret,
    // or a new binding (other than @public(key)) in a configuration, a template or an annotation, or any in a public
    // key/value (403). The person makes it themselves.
    public const string WriteConsentNotEnough = "WriteConsentNotEnough";

    // No request for a write consent waits with this code for the account: it is wrong, used, older than 15 minutes, or of
    // another account (404).
    public const string WriteConsentRequestNotFound = "WriteConsentRequestNotFound";

    // The operation needs a recent sign-in of the user (Auth:StepUp, RFC 9470): 401 with WWW-Authenticate. Signing in
    // again helps, unlike every 403.
    public const string StepUpRequired = "StepUpRequired";

    // Deleting an organization, a project or a view (with a restore window and a background purge).
    // ConfirmationRequired: the confirm parameter of a delete, restore or purge is missing or names another target
    // (400). OrganizationDeleted, ProjectDeleted, ViewDeleted: the target or its organization or project is deleted
    // (404, 409 for a create of its name); Details hold the deletion notice. DeletionInProgress: the purge has started,
    // so it can no longer be restored (409). ExhibitionInUse: the deployment's exhibition uses the target (409).
    // DefaultViewProtected: the view default is never deleted (409). TargetNotDeleted: a purge of a target that is not
    // deleted (409).
    public const string ConfirmationRequired = "ConfirmationRequired";
    public const string OrganizationDeleted = "OrganizationDeleted";
    public const string ProjectDeleted = "ProjectDeleted";
    public const string ViewDeleted = "ViewDeleted";
    public const string DeletionInProgress = "DeletionInProgress";
    public const string ExhibitionInUse = "ExhibitionInUse";
    public const string DefaultViewProtected = "DefaultViewProtected";
    public const string TargetNotDeleted = "TargetNotDeleted";

    public const string AccountExists = "AccountExists";

    // The versions of the agreements a request names are not the current ones of the deployment (Legal), or it names
    // none (409); the message names the current versions (GET v1/access/agreements).
    public const string AgreementVersionsOutdated = "AgreementVersionsOutdated";

    // A sign-up of a deployment that asks for the agreements doesn't say whether the account signs up as a business or
    // as a private person (SignedUpAs: Business or Consumer), or doesn't confirm that the person is at least 18 (400).
    public const string SignUpIncomplete = "SignUpIncomplete";

    // An acceptance as a private person for an account that is a business customer, or that accepted nothing yet (409):
    // only the operator of the platform changes a business into a private person.
    public const string BusinessToConsumerRefused = "BusinessToConsumerRefused";

    // The type of an organization (OrganizationTypes). InvalidOrganizationType: a value that is no type, or not the type the
    // organization has (400). BusinessAccountRequired: a commercial organization for an account that signed up as a private
    // person (409). PersonalOrganizationExists: an account has one personal organization, and the message names it (409).
    // OrganizationTypeChangeRefused: only the operator of the platform makes a commercial organization personal (409).
    public const string InvalidOrganizationType = "InvalidOrganizationType";
    public const string BusinessAccountRequired = "BusinessAccountRequired";
    public const string PersonalOrganizationExists = "PersonalOrganizationExists";
    public const string OrganizationTypeChangeRefused = "OrganizationTypeChangeRefused";

    public const string AccessPointExists = "AccessPointExists";
    public const string LastOwner = "LastOwner";
    public const string ElevatedRole = "ElevatedRole";
    public const string SelfRoleChange = "SelfRoleChange";
    public const string MemberNotFound = "MemberNotFound";

    public const string InvitationExists = "InvitationExists";
    public const string InvitationNotPending = "InvitationNotPending";
    public const string InvitationExpired = "InvitationExpired";
    public const string EmailNotVerified = "EmailNotVerified";
    public const string EmailMismatch = "EmailMismatch";

    // Workload identity federation: trusted issuers of a project and federation rules of its machines.
    public const string InvalidFederation = "InvalidFederation";
    public const string MachineNotFederated = "MachineNotFederated";
    public const string FederatedIssuerInUse = "FederatedIssuerInUse";

    // A machine credential kind or an operation that the project or the deployment does not support, or that the
    // machine's kind does not have, such as the reset of a Certificate machine (400).
    public const string MachineAccessNotSupported = "MachineAccessNotSupported";

    // A feature that exists but can't be used here (409): the deployment turned it off (FeatureNotOffered), or the plan of
    // the organization and its add-ons don't include it (FeatureNotInPlan). The second one is also a 403: a machine whose
    // kind left the plan, once the time its machines go on working is over.
    public const string FeatureNotOffered = "FeatureNotOffered";
    public const string FeatureNotInPlan = "FeatureNotInPlan";

    // The deployment lacks the configuration a machine operation needs: a ClientCredentials or Federated provider, the
    // AuthKit machine organization, a permission or app role of a scope, or the Entra ID service principal (501).
    public const string MachineAccessNotConfigured = "MachineAccessNotConfigured";

    // The renewal of a machine certificate before its window opens (400); the message names when it opens.
    public const string NotInRenewalWindow = "NotInRenewalWindow";

    public const string PatchInvalid = "PatchInvalid";
    public const string PatchTestFailed = "PatchTestFailed";

    public const string InvalidAnnotation = "InvalidAnnotation";
    public const string InvalidKey = "InvalidKey";
    public const string AnnotationDeleted = "AnnotationDeleted";
    public const string AnnotationNotDeleted = "AnnotationNotDeleted";

    // A condition of an annotation write does not hold (If-Match, If-None-Match): it changed since it was read, it
    // does not exist, or it already exists (412). InvalidPrecondition: such a header that is not * or a list of entity
    // tags (400).
    public const string AnnotationPreconditionFailed = "AnnotationPreconditionFailed";
    public const string InvalidPrecondition = "InvalidPrecondition";

    // Project settings: a document that breaks the rules of the catalog (400, Details hold every problem with its JSON
    // path and rule), and an If-Match of a settings write that names another version (412, Details hold the current one).
    public const string InvalidSettings = "InvalidSettings";
    public const string SettingsPreconditionFailed = "SettingsPreconditionFailed";

    public const string ValueRequired = "ValueRequired";
    public const string ValueTooLarge = "ValueTooLarge";
    public const string InvalidContentType = "InvalidContentType";
    public const string ProtectionRequired = "ProtectionRequired";
    public const string ImportInvalid = "ImportInvalid";
    public const string SecretValueMissing = "SecretValueMissing";
    public const string NotSupportedForProtection = "NotSupportedForProtection";
    public const string ReprotectNotPossible = "ReprotectNotPossible";
    public const string KeyValueNotFound = "KeyValueNotFound";
    public const string KeyValueBusy = "KeyValueBusy";
    public const string KeyValueVersionMismatch = "KeyValueVersionMismatch";
    public const string KeyValueIntegrity = "KeyValueIntegrity";
    public const string ProtectionNotAllowed = "ProtectionNotAllowed";
    public const string ProtectionNotConfigured = "ProtectionNotConfigured";
    public const string ProtectionInUse = "ProtectionInUse";
    public const string KeyEncryptionUnavailable = "KeyEncryptionUnavailable";
    public const string CustomerKeyUnavailable = "CustomerKeyUnavailable";

    // The identity provider replaced a machine's client secret, but its access audit record could not be stored: the
    // secret is withheld, and a new reset gives one.
    public const string AccessAuditUnavailable = "AccessAuditUnavailable";
    public const string CustomerKeyInvalid = "CustomerKeyInvalid";
    public const string ByokNotConfigured = "ByokNotConfigured";

    // The project limits its secrets to other machines than the caller (KeyValuePolicy.SecretDeliveryKinds): to those with
    // a certificate, possibly next to federated ones, or to federated ones alone.
    public const string MtlsRequired = "MtlsRequired";
    public const string FederationRequired = "FederationRequired";

    // A change of SecretDeliveryKinds that contradicts itself, and one that chooses machines whose credential kinds the
    // project doesn't enable or the deployment doesn't offer.
    public const string InvalidSecretDelivery = "InvalidSecretDelivery";
    public const string SecretDeliveryKindNotAvailable = "SecretDeliveryKindNotAvailable";
    public const string HttpsRequired = "HttpsRequired";
    public const string InvalidClientEncryptedValue = "InvalidClientEncryptedValue";
    public const string UnknownRecipient = "UnknownRecipient";
    public const string RecipientExists = "RecipientExists";
    public const string RecipientNotFound = "RecipientNotFound";
    public const string RecipientInvalid = "RecipientInvalid";
    public const string InvalidSecretReference = "InvalidSecretReference";
    public const string PolicyVersionMismatch = "PolicyVersionMismatch";
    public const string InvalidQuery = "InvalidQuery";
    public const string AnnotationInactive = "AnnotationInactive";

    // Export and import of a view: errors of the requests.
    public const string TransferNotReady = "TransferNotReady";
    public const string TransferLimit = "TransferLimit";
    public const string InvalidArchive = "InvalidArchive";
    public const string ArchiveTooLarge = "ArchiveTooLarge";

    // Export and import of a view: outcomes of single files in an import (SchemaViolation is a warning on a
    // forced write).
    public const string AnnotationNotFound = "AnnotationNotFound";
    public const string EmptyDocument = "EmptyDocument";
    public const string InvalidDocument = "InvalidDocument";
    public const string DuplicateFile = "DuplicateFile";
    public const string SchemaViolation = "SchemaViolation";
    public const string DocumentExists = "DocumentExists";
    public const string DependencyFailed = "DependencyFailed";

    // A configuration schema that cannot be used: the schema and configuration writes answer it with 400, and an import
    // fails its file with it (or warns of it when force stores the other side). InvalidSchema: it cannot be read, or
    // its check cannot run, for example because it applies itself to the same value again. ExternalSchemaReference: a
    // $ref is not '#' or '#/…' and would point outside the schema, which is never fetched or read.
    // SchemaValidationTimeout: reading it, or checking a document against it, takes longer than its limits.
    public const string InvalidSchema = "InvalidSchema";
    public const string ExternalSchemaReference = "ExternalSchemaReference";
    public const string SchemaValidationTimeout = "SchemaValidationTimeout";

    // A restore of a version of a configuration, a template or a schema that the version list does not show: never
    // written, expired, or (a configuration) an archive above the current version (404).
    public const string VersionNotFound = "VersionNotFound";

    // Export and import of a view: warnings of written documents.
    public const string AncestorCreated = "AncestorCreated";
    public const string AnnotationRecreated = "AnnotationRecreated";

    // The internal endpoint of the platform's own clients: a missing or wrong client key (401), more requests of one
    // address than its window allows (429, with Retry-After), and settings that are not valid until they are rolled back
    // (503).
    public const string ClientKeyInvalid = "ClientKeyInvalid";
    public const string RateLimited = "RateLimited";
    public const string ClientsConfigurationUnavailable = "ClientsConfigurationUnavailable";
}

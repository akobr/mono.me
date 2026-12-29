using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Clients;

namespace _42.Platform.Storyteller.Api;

public static class Definitions
{
    public static class Routes
    {
        // Inline constraints of route parameters. The Functions host tries the routes in the order of the function names
        // and takes the first that matches; it doesn't rank a literal segment above a parameter like ASP.NET Core does
        // (azure-functions-host#9876). Routes of one method must therefore exclude each other, and these constraints keep
        // a parameter off its literal siblings. Keep them free of braces and slashes (the template syntax and the OpenAPI
        // path filter) and of "):" and ")=" (they end a constraint in the template parser). The host matches them ignoring
        // case, so the lookaheads refuse "USAGE" and "ACCESS" too.
        public static class Constraints
        {
            // An annotation key always has a '.' after its type code; the literal segments beside {key} have none.
            public const string AnnotationKey = ":regex(\\.)";

            // The values GetDescendants accepts (AnnotationsHttp.DescendantTypes); RouteDispatchTests checks both are the same.
            public const string Descendants = ":regex(^(usages|contexts|executions|units|units-of-execution|all)$)";

            // "usage" is a reserved view name, the literal of the project's key/value usage report.
            public const string KeyValuesView = ":regex(^(?!usage$))";

            // "access" is a reserved organization name, the literal of the v1/access/... routes.
            public const string Organization = ":regex(^(?!access$))";

            // The routes of one view (v1/o/p/views/{view}/deletion, .../deletion-preview, .../restore and .../purge) have the
            // method and the length of the routes of one item of a view (v1/o/p/{view}/configuration/{key}). An annotation
            // key (it has a '.'), an annotation type and the id of a transfer are never one of these words, so the last
            // segment refuses them: a view named "views", written before the name was reserved, keeps all its data routes.
            public const string NotViewLifecycle = ":regex(^(?!(deletion|deletion-preview|restore|purge)$))";

            // Where the last segment may be such a word (a key/value key "deletion", the literals "restore" and "purge" of the
            // key/values), the {view} refuses "views", a reserved view name and the literal of the routes of one view.
            public const string View = ":regex(^(?!views$))";
        }

        public static class Access
        {
            public static class V1
            {
                public const string Account = "v1/access/account";

                // The current agreements of the deployment (section Legal) and the caller's acceptance of them; "access"
                // is a reserved organization name, so no organization route meets the literals.
                public const string Agreements = "v1/access/agreements";
                public const string AccountAgreements = $"{Account}/agreements";

                // The write consents of the caller for client apps. A code never stands in a route: codes stay out of
                // logs, and the host would mix v1/access/account/write-consents/{code} up with the routes of a view.
                public const string AccountWriteConsents = $"{Account}/write-consents";
                public const string AccountWriteConsent = $"{Account}/write-consents/{{{Parameters.Id}}}";
                public const string WriteConsentLookup = "v1/access/write-consents/lookup";
                public const string WriteConsentApprove = "v1/access/write-consents/approve";

                public const string AccessPoints = "v1/access/points";
                public const string AccessPoint = $"v1/access/points/{{{Parameters.Key}}}";
                public const string OrganizationType = $"v1/access/points/{{{Parameters.Key}}}/type";
                public const string OrganizationFeatures = $"v1/access/points/{{{Parameters.Key}}}/features";

                // The caller's projects; "access" is a reserved organization name, so no organization route meets it.
                public const string Projects = "v1/access/projects";

                // The settings of a project. The constraint keeps v1/access/points/settings for GetAccessPoint and
                // PutAccessPoint; "settings" is a reserved project and view name, so no view route meets it.
                public const string ProjectSettings = $"v1/{{{Parameters.Organization}{Constraints.Organization}}}/{{{Parameters.Project}}}/settings";

                public const string Grant = "v1/access/grant";
                public const string Revoke = "v1/access/revoke";

                public const string Members = $"v1/access/points/{{{Parameters.Key}}}/members";
                public const string Member = $"v1/access/points/{{{Parameters.Key}}}/members/{{{Parameters.AccountId}}}";

                public const string PointInvitations = $"v1/access/points/{{{Parameters.Key}}}/invitations";
                public const string PointInvitation = $"v1/access/points/{{{Parameters.Key}}}/invitations/{{{Parameters.Id}}}";
                public const string PointInvitationResend = $"v1/access/points/{{{Parameters.Key}}}/invitations/{{{Parameters.Id}}}/resend";
                public const string MyInvitations = "v1/access/invitations/mine";
                public const string InvitationAccept = $"v1/access/invitations/{{{Parameters.Id}}}/accept";
                public const string InvitationDecline = $"v1/access/invitations/{{{Parameters.Id}}}/decline";

                // The exhibition (the deployment's demo project) and the caller's join of it as a Reader; "access" is a
                // reserved organization name, so no organization route meets the literals.
                public const string Exhibition = "v1/access/exhibition";
                public const string ExhibitionJoin = $"{Exhibition}/join";

                public const string Machines = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/access/machines";
                public const string Machine = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/access/machines/{{{Parameters.Id}}}";

                public const string CertificateAuthority = "v1/access/certificate-authority";
                public const string MachineAuthentication = $"v1/access/points/{{{Parameters.Key}}}/machine-authentication";
                public const string AccessAudit = $"v1/access/points/{{{Parameters.Key}}}/audit";

                // The lifecycle of an organization or a project: what its delete would remove, its delete (DELETE on
                // AccessPoint), its deletion, its restore and its purge; and the caller's open deletions. "access" is a
                // reserved organization name, so no organization route meets the literals.
                public const string AccessPointDeletionPreview = $"{AccessPoint}/deletion-preview";
                public const string AccessPointDeletion = $"{AccessPoint}/deletion";
                public const string AccessPointRestore = $"{AccessPoint}/restore";
                public const string AccessPointPurge = $"{AccessPoint}/purge";
                public const string Deletions = "v1/access/deletions";

                public const string MachineCertificateRenew = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/access/machines/{{{Parameters.Id}}}/certificate/renew";
                public const string MachineFederationRules = $"{Machine}/federation-rules";

                // Workload identity federation: the project's trusted issuers and its RFC 8693 token endpoint.
                public const string FederatedIssuers = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/access/issuers";
                public const string FederatedIssuer = $"{FederatedIssuers}/{{{Parameters.Name}}}";
                public const string MachineToken = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/access/token";
                public const string SharedCertificates = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/access/certificates";
                public const string SharedCertificate = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/access/certificates/{{{Parameters.Thumbprint}}}";

                // The RFC 8693 exchange of user tokens by actors (Auth:TokenExchange); "access" is a reserved organization
                // name, so it never meets a project route.
                public const string UserToken = "v1/access/token";
            }

            // Discovery of the Storyteller issuer under the API base (/api/.well-known/...): RFC 8414 metadata and the
            // JWKS of its signing keys. Not versioned, as the RFCs name the documents.
            public static class WellKnown
            {
                public const string AuthorizationServer = ".well-known/oauth-authorization-server";
                public const string Jwks = ".well-known/jwks.json";
            }
        }

        public static class Auth
        {
            public static class V1
            {
                public const string Configuration = "v1/auth/configuration";
            }
        }

        public static class Health
        {
            public static class V1
            {
                // Three literal segments: no route of a tenant is that short.
                public const string Build = "v1/health/build";
            }
        }

        // Outside the public API: no OpenAPI document and no SDK has these routes.
        public static class Internal
        {
            public static class V1
            {
                public const string ClientsConfiguration = ClientsContract.ConfigurationRoute;
            }
        }

        public static class Annotations
        {
            public static class V1
            {
                public const string Annotations = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/annotations";
                public const string AnnotationsSimple = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/annotations/simple";

                // The constrained {key} and {descendants} never take a literal sibling ("simple", "deleted", "history"), so
                // the host's order of the functions decides nothing; DeletedAnnotation needs no constraint, as {key} of
                // Descendants refuses "deleted".
                public const string Annotation = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/annotations/{{{Parameters.Key}{Constraints.AnnotationKey}}}";
                public const string Descendants = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/annotations/{{{Parameters.Key}{Constraints.AnnotationKey}}}/{{{Parameters.Descendants}{Constraints.Descendants}}}";
                public const string History = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/annotations/{{{Parameters.Key}{Constraints.AnnotationKey}}}/history";

                public const string Deleted = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/annotations/deleted";
                public const string DeletedAnnotation = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/annotations/deleted/{{{Parameters.Key}}}";
                public const string DeletedLookup = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/annotations/deleted/lookup";
                public const string DeletedRestore = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/annotations/deleted/restore";

                public const string Responsibilities = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/responsibilities";
                public const string Subjects = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/subjects";
                public const string Usages = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/usages";
                public const string Contexts = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/contexts";
                public const string Executions = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/executions";
                public const string Units = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/units";
                public const string UnitsOfExecution = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/units-of-execution";
            }
        }

        public static class Bindings
        {
            public static class V1
            {
                // The organization is never "access", so the route doesn't take the access point of an organization "bindings".
                public const string Bindings = $"v1/{{{Parameters.Organization}{Constraints.Organization}}}/{{{Parameters.Project}}}/bindings";
            }
        }

        public static class Views
        {
            public static class V1
            {
                // The organization is never "access", so the routes don't take the access point of an organization "views"
                // (GET v1/access/points/views) or its machine authentication (PUT v1/access/points/views/machine-authentication).
                public const string Views = $"v1/{{{Parameters.Organization}{Constraints.Organization}}}/{{{Parameters.Project}}}/views";
                public const string View = $"v1/{{{Parameters.Organization}{Constraints.Organization}}}/{{{Parameters.Project}}}/views/{{{Parameters.View}}}";

                // The lifecycle of a view: what its delete would remove, its delete (DELETE on View), its deletion, its
                // restore and its purge. The routes of a view's data that these would meet refuse the words of these routes
                // in their last segment (Constraints.NotViewLifecycle), or the literal "views" in their {view}
                // (Constraints.View).
                public const string ViewDeletionPreview = $"{View}/deletion-preview";
                public const string ViewDeletion = $"{View}/deletion";
                public const string ViewRestore = $"{View}/restore";
                public const string ViewPurge = $"{View}/purge";
            }
        }

        public static class Configuration
        {
            public static class V1
            {
                public const string Configurations = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configurations";

                // The {key} is none of the words of a view's lifecycle routes, so the route doesn't take them
                // (v1/o/p/views/configuration/restore).
                public const string Configuration = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration/{{{Parameters.Key}{Constraints.NotViewLifecycle}}}";
                public const string ConfigurationResolved = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration/{{{Parameters.Key}}}/resolved";

                // Under the configuration's own path, so a client that invalidates the configuration covers it too.
                public const string ConfigurationComposition = $"{Configuration}/composition";

                public const string Versions = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration/{{{Parameters.Key}}}/versions";
                public const string Version = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration/{{{Parameters.Key}}}/versions/{{{Parameters.Version}}}";
                public const string VersionDiff = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration/{{{Parameters.Key}}}/versions/{{{Parameters.Version}}}/diff";
                public const string VersionDiffCustom = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration/{{{Parameters.Key}}}/versions/{{{Parameters.Version}}}/diff/{{{Parameters.VersionFrom}}}";
                public const string VersionRestore = $"{Version}/restore";
                public const string ViewDiff = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration/{{{Parameters.Key}}}/diff/{{{Parameters.ViewTo}}}";
            }
        }

        public static class Transfers
        {
            public static class V1
            {
                // Literal segments after the view. The {id} of an export or an import is none of the words of a view's
                // lifecycle routes, so the route doesn't take them (v1/o/p/views/exports/deletion).
                public const string Exports = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/exports";
                public const string Export = $"{Exports}/{{{Parameters.Id}{Constraints.NotViewLifecycle}}}";
                public const string ExportArchive = $"{Exports}/{{{Parameters.Id}}}/archive";
                public const string Imports = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/imports";
                public const string Import = $"{Imports}/{{{Parameters.Id}{Constraints.NotViewLifecycle}}}";
            }
        }

        public static class ConfigurationSchema
        {
            public static class V1
            {
                public const string Schemas = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration-schemas";
                public const string SchemaType = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration-schema/type/{{{Parameters.AnnotationType}}}";

                // {key} is an annotation key, so the routes of a key never take the literal "type" of the type routes.
                public const string SchemaAnnotation = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration-schema/{{{Parameters.Key}{Constraints.AnnotationKey}}}";
                public const string SchemaDescendantType = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration-schema/{{{Parameters.Key}{Constraints.AnnotationKey}}}/type/{{{Parameters.AnnotationType}}}";
                public const string SchemaCombined = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/configuration-schema/{{{Parameters.Key}{Constraints.AnnotationKey}}}/definition";

                public const string SchemaTypeVersions = $"{SchemaType}/versions";
                public const string SchemaTypeVersion = $"{SchemaType}/versions/{{{Parameters.Version}}}";
                public const string SchemaTypeVersionDiff = $"{SchemaTypeVersion}/diff";
                public const string SchemaTypeVersionDiffCustom = $"{SchemaTypeVersionDiff}/{{{Parameters.VersionFrom}}}";
                public const string SchemaTypeVersionRestore = $"{SchemaTypeVersion}/restore";

                public const string SchemaAnnotationVersions = $"{SchemaAnnotation}/versions";
                public const string SchemaAnnotationVersion = $"{SchemaAnnotation}/versions/{{{Parameters.Version}}}";
                public const string SchemaAnnotationVersionDiff = $"{SchemaAnnotationVersion}/diff";
                public const string SchemaAnnotationVersionDiffCustom = $"{SchemaAnnotationVersionDiff}/{{{Parameters.VersionFrom}}}";
                public const string SchemaAnnotationVersionRestore = $"{SchemaAnnotationVersion}/restore";

                public const string SchemaDescendantTypeVersions = $"{SchemaDescendantType}/versions";
                public const string SchemaDescendantTypeVersion = $"{SchemaDescendantType}/versions/{{{Parameters.Version}}}";
                public const string SchemaDescendantTypeVersionDiff = $"{SchemaDescendantTypeVersion}/diff";
                public const string SchemaDescendantTypeVersionDiffCustom = $"{SchemaDescendantTypeVersionDiff}/{{{Parameters.VersionFrom}}}";
                public const string SchemaDescendantTypeVersionRestore = $"{SchemaDescendantTypeVersion}/restore";
            }
        }

        public static class KeyValues
        {
            public static class V1
            {
                // View-scoped: the pairs of a view. The collection actions are POST only, and a key is never addressed by POST,
                // so a key named "restore" or "export" still reaches the key functions with GET, PUT and DELETE.
                public const string KeyValues = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/key-values";

                // The base of the routes that a view's lifecycle routes would meet (v1/o/p/views/key-values/restore and
                // .../deletion, where "deletion" is also a valid key): their {view} is never "views".
                private const string KeyValuesBesideViews = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}{Constraints.View}}}/key-values";

                // The list (GET) of KeyValues, whose view is never "usage", so it doesn't take the project's usage report
                // (Usage); the other routes of the view have no sibling of their method and length.
                public const string List = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}{Constraints.KeyValuesView}}}/key-values";
                public const string KeyValue = $"{KeyValues}/{{{Parameters.Key}}}";

                // The read (GET) of KeyValue.
                public const string KeyValueRead = $"{KeyValuesBesideViews}/{{{Parameters.Key}}}";
                public const string Restore = $"{KeyValuesBesideViews}/restore";
                public const string Purge = $"{KeyValuesBesideViews}/purge";
                public const string Protect = $"{KeyValues}/protect";
                public const string Export = $"{KeyValues}/export";
                public const string Import = $"{KeyValues}/import";

                public const string Versions = $"{KeyValue}/versions";
                public const string Version = $"{Versions}/{{{Parameters.Version}}}";
                public const string VersionDiff = $"{Version}/diff";
                public const string VersionDiffCustom = $"{VersionDiff}/{{{Parameters.VersionFrom}}}";

                // Project-scoped: the literal "key-values" takes the place of the view, so "key-values" is a reserved view name.
                public const string ProjectKeyValues = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/key-values";
                public const string Policy = $"{ProjectKeyValues}/policy";
                public const string ByokSetup = $"{Policy}/byok/setup";
                public const string ByokVerify = $"{Policy}/byok/verify";
                public const string Rotate = $"{Policy}/rotate";
                public const string Recipients = $"{ProjectKeyValues}/recipients";
                public const string Recipient = $"{Recipients}/{{{Parameters.Id}}}";
                // "access" is no organization: v1/access/points/key-values/audit is the access audit of an access point.
                public const string Audit = $"v1/{{{Parameters.Organization}{Constraints.Organization}}}/{{{Parameters.Project}}}/key-values/audit";
                public const string Usage = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/usage/key-values";
            }
        }

        public static class Template
        {
            public static class V1
            {
                public const string Templates = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/templates";

                // The {annotationType} is none of the words of a view's lifecycle routes, so the route doesn't take them
                // (v1/o/p/views/template/deletion).
                public const string Template = $"v1/{{{Parameters.Organization}}}/{{{Parameters.Project}}}/{{{Parameters.View}}}/template/{{{Parameters.AnnotationType}{Constraints.NotViewLifecycle}}}";

                public const string Versions = $"{Template}/versions";
                public const string Version = $"{Template}/versions/{{{Parameters.Version}}}";
                public const string VersionDiff = $"{Template}/versions/{{{Parameters.Version}}}/diff";
                public const string VersionDiffCustom = $"{Template}/versions/{{{Parameters.Version}}}/diff/{{{Parameters.VersionFrom}}}";
                public const string VersionRestore = $"{Version}/restore";
            }
        }
    }

    public static class RouteIds
    {
        public static class Access
        {
            public const string GetAccount = nameof(GetAccount);
            public const string CreateAccount = nameof(CreateAccount);

            public const string GetAgreements = nameof(GetAgreements);
            public const string AcceptAgreements = nameof(AcceptAgreements);

            public const string RequestWriteConsent = nameof(RequestWriteConsent);
            public const string GetWriteConsents = nameof(GetWriteConsents);
            public const string RevokeWriteConsent = nameof(RevokeWriteConsent);
            public const string FindWriteConsentRequest = nameof(FindWriteConsentRequest);
            public const string ApproveWriteConsent = nameof(ApproveWriteConsent);

            public const string GetAccessPoints = nameof(GetAccessPoints);
            public const string GetAccessPoint = nameof(GetAccessPoint);
            public const string CreateAccessPoint = nameof(CreateAccessPoint);
            public const string UpdateAccessPoint = nameof(UpdateAccessPoint);
            public const string SetOrganizationType = nameof(SetOrganizationType);
            public const string GetOrganizationFeatures = nameof(GetOrganizationFeatures);
            public const string GetProjects = nameof(GetProjects);

            public const string GetProjectSettings = nameof(GetProjectSettings);
            public const string SetProjectSettings = nameof(SetProjectSettings);
            public const string PatchProjectSettings = nameof(PatchProjectSettings);

            public const string GrantUserAccess = nameof(GrantUserAccess);
            public const string RevokeUserAccess = nameof(RevokeUserAccess);

            public const string GetMembers = nameof(GetMembers);
            public const string SetMemberRole = nameof(SetMemberRole);
            public const string RemoveMember = nameof(RemoveMember);
            public const string GetAccessAudit = nameof(GetAccessAudit);

            public const string GetAccessPointDeletionPreview = nameof(GetAccessPointDeletionPreview);
            public const string DeleteAccessPoint = nameof(DeleteAccessPoint);
            public const string GetAccessPointDeletion = nameof(GetAccessPointDeletion);
            public const string GetDeletions = nameof(GetDeletions);
            public const string RestoreAccessPoint = nameof(RestoreAccessPoint);
            public const string PurgeAccessPoint = nameof(PurgeAccessPoint);

            public const string GetInvitations = nameof(GetInvitations);
            public const string CreateInvitation = nameof(CreateInvitation);
            public const string ResendInvitation = nameof(ResendInvitation);
            public const string RevokeInvitation = nameof(RevokeInvitation);
            public const string GetMyInvitations = nameof(GetMyInvitations);
            public const string AcceptInvitation = nameof(AcceptInvitation);
            public const string DeclineInvitation = nameof(DeclineInvitation);

            public const string GetExhibition = nameof(GetExhibition);
            public const string JoinExhibition = nameof(JoinExhibition);

            public const string GetMachineAccesses = nameof(GetMachineAccesses);
            public const string GetMachineAccess = nameof(GetMachineAccess);
            public const string CreateMachineAccess = nameof(CreateMachineAccess);

            public const string ResetMachineAccess = nameof(ResetMachineAccess);
            public const string DeleteMachineAccess = nameof(DeleteMachineAccess);

            public const string GetCertificateAuthority = nameof(GetCertificateAuthority);
            public const string GetMachineAuthentication = nameof(GetMachineAuthentication);
            public const string SetMachineAuthentication = nameof(SetMachineAuthentication);

            public const string RenewMachineCertificate = nameof(RenewMachineCertificate);
            public const string GetSharedCertificates = nameof(GetSharedCertificates);
            public const string IssueSharedCertificate = nameof(IssueSharedCertificate);
            public const string RevokeSharedCertificate = nameof(RevokeSharedCertificate);

            public const string GetFederatedIssuers = nameof(GetFederatedIssuers);
            public const string GetFederatedIssuer = nameof(GetFederatedIssuer);
            public const string SetFederatedIssuer = nameof(SetFederatedIssuer);
            public const string DeleteFederatedIssuer = nameof(DeleteFederatedIssuer);
            public const string SetMachineFederationRules = nameof(SetMachineFederationRules);
            public const string ExchangeMachineToken = nameof(ExchangeMachineToken);
            public const string ExchangeUserToken = nameof(ExchangeUserToken);
            public const string GetAuthorizationServerMetadata = nameof(GetAuthorizationServerMetadata);
            public const string GetJsonWebKeySet = nameof(GetJsonWebKeySet);

            public const string GetAuthConfiguration = nameof(GetAuthConfiguration);
        }

        public static class Health
        {
            public const string GetBuild = nameof(GetBuild);
        }

        public static class Bindings
        {
            public const string GetBindingCatalog = nameof(GetBindingCatalog);
        }

        public static class Views
        {
            public const string GetViews = nameof(GetViews);
            public const string CreateView = nameof(CreateView);
            public const string UpdateView = nameof(UpdateView);

            public const string GetViewDeletionPreview = nameof(GetViewDeletionPreview);
            public const string DeleteView = nameof(DeleteView);
            public const string GetViewDeletion = nameof(GetViewDeletion);
            public const string RestoreView = nameof(RestoreView);
            public const string PurgeView = nameof(PurgeView);
        }

        public static class Annotations
        {
            public const string GetAnnotations = nameof(GetAnnotations);
            public const string SetAnnotations = nameof(SetAnnotations);
            public const string SetAnnotationsSimple = nameof(SetAnnotationsSimple);

            public const string GetAnnotation = nameof(GetAnnotation);
            public const string SetAnnotation = nameof(SetAnnotation);
            public const string PatchAnnotation = nameof(PatchAnnotation);
            public const string DeleteAnnotation = nameof(DeleteAnnotation);
            public const string GetDescendants = nameof(GetDescendants);
            public const string GetAnnotationHistory = nameof(GetAnnotationHistory);

            public const string GetDeletedAnnotations = nameof(GetDeletedAnnotations);
            public const string GetDeletedAnnotation = nameof(GetDeletedAnnotation);
            public const string FindDeletedAnnotations = nameof(FindDeletedAnnotations);
            public const string RestoreAnnotations = nameof(RestoreAnnotations);
            public const string PurgeAnnotation = nameof(PurgeAnnotation);

            public const string GetResponsibilities = nameof(GetResponsibilities);
            public const string GetSubjects = nameof(GetSubjects);
            public const string GetUsages = nameof(GetUsages);
            public const string GetContexts = nameof(GetContexts);
            public const string GetExecutions = nameof(GetExecutions);
            public const string GetUnits = nameof(GetUnits);
            public const string GetUnitsOfExecution = nameof(GetUnitsOfExecution);
        }

        public static class Configuration
        {
            public const string GetConfigurations = nameof(GetConfigurations);
            public const string GetConfiguration = nameof(GetConfiguration);
            public const string GetResolvedConfiguration = nameof(GetResolvedConfiguration);
            public const string GetConfigurationComposition = nameof(GetConfigurationComposition);
            public const string SetConfiguration = nameof(SetConfiguration);
            public const string PatchConfiguration = nameof(PatchConfiguration);
            public const string DeleteConfiguration = nameof(DeleteConfiguration);

            public const string GetConfigurationVersions = nameof(GetConfigurationVersions);
            public const string GetConfigurationVersion = nameof(GetConfigurationVersion);
            public const string GetConfigurationVersionDiff = nameof(GetConfigurationVersionDiff);
            public const string GetConfigurationVersionDiffCustom = nameof(GetConfigurationVersionDiffCustom);
            public const string RestoreConfigurationVersion = nameof(RestoreConfigurationVersion);
            public const string GetConfigurationViewDiff = nameof(GetConfigurationViewDiff);
        }

        public static class Transfers
        {
            public const string StartViewExport = nameof(StartViewExport);
            public const string GetViewExport = nameof(GetViewExport);
            public const string GetViewExportArchive = nameof(GetViewExportArchive);
            public const string StartViewImport = nameof(StartViewImport);
            public const string GetViewImport = nameof(GetViewImport);
        }

        public static class ConfigurationSchema
        {
            public const string GetConfigurationSchemas = nameof(GetConfigurationSchemas);
            public const string GetConfigurationSchema = nameof(GetConfigurationSchema);
            public const string SetConfigurationSchema = nameof(SetConfigurationSchema);
            public const string DeleteConfigurationSchema = nameof(DeleteConfigurationSchema);

            public const string GetAnnotationSchema = nameof(GetAnnotationSchema);
            public const string SetAnnotationSchema = nameof(SetAnnotationSchema);
            public const string DeleteAnnotationSchema = nameof(DeleteAnnotationSchema);

            public const string GetDescendantTypeSchema = nameof(GetDescendantTypeSchema);
            public const string SetDescendantTypeSchema = nameof(SetDescendantTypeSchema);
            public const string DeleteDescendantTypeSchema = nameof(DeleteDescendantTypeSchema);

            public const string GetCombinedConfigurationSchema = nameof(GetCombinedConfigurationSchema);

            public const string GetSchemaVersions = nameof(GetSchemaVersions);
            public const string GetSchemaVersion = nameof(GetSchemaVersion);
            public const string GetSchemaVersionDiff = nameof(GetSchemaVersionDiff);
            public const string GetSchemaVersionDiffCustom = nameof(GetSchemaVersionDiffCustom);
            public const string RestoreSchemaVersion = nameof(RestoreSchemaVersion);

            public const string GetAnnotationSchemaVersions = nameof(GetAnnotationSchemaVersions);
            public const string GetAnnotationSchemaVersion = nameof(GetAnnotationSchemaVersion);
            public const string GetAnnotationSchemaVersionDiff = nameof(GetAnnotationSchemaVersionDiff);
            public const string GetAnnotationSchemaVersionDiffCustom = nameof(GetAnnotationSchemaVersionDiffCustom);
            public const string RestoreAnnotationSchemaVersion = nameof(RestoreAnnotationSchemaVersion);

            public const string GetDescendantTypeSchemaVersions = nameof(GetDescendantTypeSchemaVersions);
            public const string GetDescendantTypeSchemaVersion = nameof(GetDescendantTypeSchemaVersion);
            public const string GetDescendantTypeSchemaVersionDiff = nameof(GetDescendantTypeSchemaVersionDiff);
            public const string GetDescendantTypeSchemaVersionDiffCustom = nameof(GetDescendantTypeSchemaVersionDiffCustom);
            public const string RestoreDescendantTypeSchemaVersion = nameof(RestoreDescendantTypeSchemaVersion);
        }

        public static class KeyValues
        {
            public const string GetKeyValues = nameof(GetKeyValues);
            public const string GetKeyValue = nameof(GetKeyValue);
            public const string SetKeyValue = nameof(SetKeyValue);
            public const string DeleteKeyValue = nameof(DeleteKeyValue);
            public const string RestoreKeyValues = nameof(RestoreKeyValues);
            public const string PurgeKeyValues = nameof(PurgeKeyValues);
            public const string ProtectKeyValues = nameof(ProtectKeyValues);

            public const string GetKeyValueVersions = nameof(GetKeyValueVersions);
            public const string GetKeyValueVersion = nameof(GetKeyValueVersion);
            public const string GetKeyValueVersionDiff = nameof(GetKeyValueVersionDiff);
            public const string GetKeyValueVersionDiffCustom = nameof(GetKeyValueVersionDiffCustom);

            public const string ExportKeyValues = nameof(ExportKeyValues);
            public const string ImportKeyValues = nameof(ImportKeyValues);

            public const string GetKeyValuePolicy = nameof(GetKeyValuePolicy);
            public const string SetKeyValuePolicy = nameof(SetKeyValuePolicy);
            public const string GetByokSetup = nameof(GetByokSetup);
            public const string VerifyByok = nameof(VerifyByok);
            public const string RotateKeyValueKey = nameof(RotateKeyValueKey);

            public const string GetRecipients = nameof(GetRecipients);
            public const string AddRecipient = nameof(AddRecipient);
            public const string UpdateRecipient = nameof(UpdateRecipient);
            public const string RemoveRecipient = nameof(RemoveRecipient);

            public const string GetKeyValueAudit = nameof(GetKeyValueAudit);
            public const string GetKeyValueUsage = nameof(GetKeyValueUsage);
        }

        public static class Template
        {
            public const string GetTemplates = nameof(GetTemplates);
            public const string GetTemplate = nameof(GetTemplate);
            public const string SetTemplate = nameof(SetTemplate);
            public const string PatchTemplate = nameof(PatchTemplate);
            public const string DeleteTemplate = nameof(DeleteTemplate);

            public const string GetTemplateVersions = nameof(GetTemplateVersions);
            public const string GetTemplateVersion = nameof(GetTemplateVersion);
            public const string GetTemplateVersionDiff = nameof(GetTemplateVersionDiff);
            public const string GetTemplateVersionDiffCustom = nameof(GetTemplateVersionDiffCustom);
            public const string RestoreTemplateVersion = nameof(RestoreTemplateVersion);
        }
    }

    public static class Parameters
    {
        public const string Organization = "organization";
        public const string Project = "project";
        public const string View = "view";
        public const string Id = "id";
        public const string Key = "key";
        public const string NameQuery = "nameQuery";
        public const string ContinuationToken = "continuationToken";
        public const string Descendants = "descendants";
        public const string Version = "version";
        public const string VersionFrom = "versionFrom";
        public const string ViewTo = "viewTo";
        public const string AnnotationType = "annotationType";
        public const string Thumbprint = "thumbprint";
        public const string AccountId = "accountId";
        public const string Discover = "discover";
        public const string KeyPrefix = "keyPrefix";
        public const string Format = "format";
        public const string Force = "force";
        public const string Roots = "roots";
        public const string DeletionId = "deletionId";
        public const string Protection = "protection";
        public const string State = "state";
        public const string IncludeValues = "includeValues";
        public const string Reveal = "reveal";
        public const string IncludeDeleted = "includeDeleted";
        public const string Permanent = "permanent";
        public const string ExpectedVersion = "expectedVersion";
        public const string Mode = "mode";
        public const string DryRun = "dryRun";
        public const string Operation = "operation";
        public const string Action = "action";
        public const string Target = "target";
        public const string From = "from";
        public const string To = "to";
        public const string IncludeInactive = "includeInactive";
        public const string FileName = "fileName";
        public const string Include = "include";
        public const string Existing = "existing";
        public const string Name = "name";
        public const string Confirm = "confirm";

        // Request headers; HeaderNames.IfNoneMatch and IfMatch are not constants, so attributes cannot use them.
        public const string IfNoneMatch = "If-None-Match";
        public const string IfMatch = "If-Match";
    }

    public static class Tags
    {
        public const string Access = nameof(Access);
        public const string Annotations = nameof(Annotations);
        public const string Configurations = nameof(Configurations);
        public const string Schemas = nameof(Schemas);
        public const string Templates = nameof(Templates);
        public const string KeyValues = nameof(KeyValues);
        public const string Transfers = nameof(Transfers);
        public const string Health = nameof(Health);
    }

    public static class Descriptions
    {
        public const string ResponseAccount = "Details about the log in account, contains all accessible access points and the agreements it accepted.";
        public const string ResponseBadRequest = "The request is not well formed.";
        public const string ResponseBadRequestDescendantType = "The request is not well formed, or the descendant type cannot descend from the annotation key (ErrorCode InvalidKey).";
        public const string ResponseBadRequestMachineAccessCreate = "The annotation key is not valid (ErrorCode InvalidKey), a scope doesn't exist, the scopes have no runtime scope, or the project does not enable the credential kind or its shared certificate, or every kind it enables is turned off by the deployment (ErrorCode MachineAccessNotSupported).";

        // The 501 of the machine routes whose credential kind needs configuration the deployment lacks.
        // The 409 of what exists but can't be used here: the deployment turned it off, or the plan of the organization and
        // its add-ons don't include it.
        public const string ResponseConflictMachineAccessCreate = "This deployment doesn't offer the credential kind (ErrorCode FeatureNotOffered), or" + NotInPlanKind + ". Or the plan of the organization could not be recorded (Conflict); try again.";
        public const string ResponseConflictMachineAccessReset = "Another reset replaced the API key meanwhile, or the machine changed concurrently (Conflict): reload and retry. Or " + NotOfferedKind + ".";
        public const string ResponseConflictSharedCertificate = "This deployment doesn't offer machines with a certificate and an API key (ErrorCode FeatureNotOffered), or" + NotInPlanKind + ". Or the plan of the organization could not be recorded (Conflict); try again.";
        public const string ResponseConflictMachineAuthentication = "The project changed concurrently twice in a row, this policy changed while the request was checked, or, for a request through an actor that may not reveal secrets, the machines that get secrets did (Conflict); try again. Or the policy enables a kind that it didn't enable before, and " + NotOfferedKind + ", or" + NotInPlanKind + ".";
        public const string ResponseConflictSecretRead = "This deployment doesn't offer the protection level of the secret now (ErrorCode FeatureNotOffered): the value is kept, but can't be read.";
        public const string ResponseConflictKeyValueSet = "The level is not allowed in the project (ProtectionNotAllowed), this deployment doesn't offer it (FeatureNotOffered), the plan of the organization doesn't include it for a new secret (FeatureNotInPlan), or the key changed concurrently too often (KeyValueBusy).";
        public const string ResponseConflictKeyValueProtect = "The target level is not allowed in the project (ProtectionNotAllowed), this deployment doesn't offer it (FeatureNotOffered), or the plan of the organization doesn't include it (FeatureNotInPlan).";
        public const string ResponseConflictKeyValueImport = "This deployment stopped offering a level while the import compared its stored values (ErrorCode FeatureNotOffered); nothing was written.";
        public const string ResponseConflictLevelNotOffered = "This deployment doesn't offer the protection level now (ErrorCode FeatureNotOffered).";

        public const string ResponseNotImplementedMachineAccess = "The deployment does not configure what the machine's credential kind needs: its ClientCredentials or Federated provider, the permission or app role of a scope, or the Entra ID service principal (MachineAccessNotConfigured).";

        // The 401 of the routes machines and users call. Data scopes are no part of it: a machine without the scopes of
        // the operation is authenticated and gets 403.
        public const string ResponseUnauthorized = "Authentication issues: missing or invalid credentials, a user token without " + Scopes.User.Impersonation + ", or a machine the project does not know or whose credential kind it does not enable.";

        // The 401 and 403 of the routes for users only: machines are refused whatever their credentials carry.
        public const string ResponseUnauthorizedUserOnly = "Authentication issues: missing or invalid credentials, or a token that does not act for a user (the scope " + Scopes.User.Impersonation + " is missing).";
        public const string ResponseForbiddenUserOnly = "Only users may call this operation: a machine is refused (ErrorCode AccessDenied), and so is a user whose role on the organization or project does not allow it (ErrorCode AccessDenied).";

        public const string ResponseForbidden = "The caller is authenticated, but its role on the organization or project does not allow the operation (ErrorCode AccessDenied), or it is a machine restricted to an annotation that addresses another annotation or the whole project (ErrorCode AnnotationRestricted), or one" + MachineKindEnded;

        // The 400 of a route whose organization, project or view is no name (RouteNames), on every operation with an
        // organization in its path that documents no 400 of its own (InvalidNameResponseDocumentFilter).
        public const string ResponseInvalidName = "The route names no organization, project or view (ErrorCode InvalidName): an organization or project breaks the name rules, or a view is not one segment of a key.";

        // The last sentence of the 403 of every user operation that is not a GET and not in ReadOnlyOperations
        // (ForbiddenResponseDocumentFilter): the restriction ReadOnly refuses it before any role check.
        public const string ForbiddenActorReadOnly = "Through an actor, a client app that may only read gets 403 with ErrorCode ActorReadOnly, or WriteConsentNotEnough where the person can allow it other changes.";

        // The same sentence for a write the person can allow to a client app (WriteConsentOperations).
        public const string ForbiddenActorNeedsConsent = "Through an actor, a client app that may only read gets 403 with ErrorCode ActorReadOnly; or WriteConsentRequired where the person can allow it to write in the project (RequestWriteConsent), and WriteConsentNotEnough when no such consent covers the change (a secret, a new binding other than @public(key), a permanent delete).";

        // The last sentence of the 403 of the operations no actor may call (ActorRefusedOperations): the delete, restore
        // and purge of an organization, a project or a view, and the write consents. It takes the place of
        // ForbiddenActorReadOnly there.
        public const string ForbiddenActorRefused = "Through any actor (a client app that acts for the person, such as an AI assistant), the operation is refused with 403 and ErrorCode ActorRestricted, whatever the client app may do otherwise.";

        // The 403 of the routes machines call: a machine needs the scopes of the operation, stored on it and carried by
        // its credentials, a management operation its runtime scope and its management scope; users need only the role.
        public const string ResponseForbiddenAnnotationRead = ResponseForbidden + MachineNeedsScope + Scopes.Annotation.Read + MachineDenied;
        public const string ResponseForbiddenAnnotationWrite = ResponseForbidden + MachineNeedsScope + Scopes.Annotation.Write + MachineDenied;
        public const string ResponseForbiddenManagementAnnotationManage = ResponseForbidden + MachineNeedsScopes + Scopes.Annotation.Write + " and " + Scopes.Annotation.Manage + MachineDenied;
        public const string ResponseForbiddenConfigurationRead = ResponseForbidden + MachineNeedsScope + Scopes.Configuration.Read + MachineDenied;
        public const string ResponseForbiddenConfigurationWrite = ResponseForbidden + MachineNeedsScope + Scopes.Configuration.Write + MachineDenied;
        public const string ResponseForbiddenManagementSchemaWrite = ResponseForbidden + MachineNeedsScopes + Scopes.Configuration.Write + " and " + Scopes.Schema.Write + MachineDenied;
        public const string ResponseForbiddenManagementTemplateWrite = ResponseForbidden + MachineNeedsScopes + Scopes.Configuration.Write + " and " + Scopes.Template.Write + MachineDenied;
        public const string ResponseForbiddenManagementKeyValueManage = ResponseForbidden + MachineNeedsScopes + Scopes.Configuration.Write + " and " + Scopes.KeyValue.Manage + " (AccessDenied); restoring a secret key also needs " + Scopes.Secrets.Write + ".";

        // Project metadata: every machine of the project reads it, also one restricted to an annotation.
        public const string ResponseForbiddenViews = MetadataForbidden + " A machine needs one of the scopes " + Scopes.Annotation.Read + " or " + Scopes.Configuration.Read + " (AccessDenied); discovering the views (discover=true) and listing the deleted ones (includeDeleted=true) are for users with the Administrator role only.";
        public const string ResponseForbiddenBindingCatalog = MetadataForbidden + MachineNeedsScope + Scopes.Configuration.Read + MachineDenied;
        public const string ResponseForbiddenProjectSettings = MetadataForbidden + " A machine needs one of the scopes " + Scopes.Annotation.Read + " or " + Scopes.Configuration.Read + " (AccessDenied).";

        // The writes of project settings: users with the Administrator role only, a machine is refused first.
        public const string ResponseForbiddenProjectSettingsWrite = ResponseForbiddenUserOnly + " Changing the project settings needs the Administrator role.";

        // Create, reset and the federation rules: a machine's scopes may not exceed what its creator may do or grant.
        public const string ResponseForbiddenMachineScopes = ResponseForbiddenUserOnly + " Creating a machine, resetting it, replacing its federation rules or deleting it needs the Contributor role, ContributorWithSecrets when the machine has a Secrets scope and Administrator when it has a management scope (ErrorCode AccessDenied). Creating, resetting or replacing the federation rules of a machine with a Secrets scope is refused when the token acts through an actor that may not reveal secrets (ErrorCode ActorRestricted).";

        // Replacing a trusted issuer redirects the tokens of the machines whose rules name it, as new rules would.
        public const string ResponseForbiddenFederatedIssuerReplace = ResponseForbiddenUserOnly + " Replacing an existing trusted issuer is refused when the token acts through an actor that may not reveal secrets (ErrorCode ActorRestricted).";

        // A role that reads secrets gives a person secret reads, as a machine with a Secrets scope gives them to a machine.
        public const string ResponseForbiddenRoleGrant = ResponseForbiddenUserOnly + " Granting the role ContributorWithSecrets or higher is refused when the token acts through an actor that may not reveal secrets (ErrorCode ActorRestricted).";

        // Nor may such an actor give the secrets to more machines (SecretDelivery): by the policy, or by enabling the
        // credential kind of machines that have a Secrets scope.
        public const string ResponseForbiddenKeyValuePolicy = ResponseForbiddenUserOnly + " Giving the secrets to more machines (SecretDeliveryKinds) is refused when the token acts through an actor that may not reveal secrets (ErrorCode ActorRestricted).";
        public const string ResponseForbiddenMachineAuthentication = ResponseForbiddenUserOnly + " Enabling a credential kind whose machines then get secrets, because the project has one with a Secrets scope, is refused when the token acts through an actor that may not reveal secrets (ErrorCode ActorRestricted).";
        public const string ResponseBadRequestKeyValuePolicy = ResponseBadRequest + " SecretDeliveryKinds that names an unknown kind or contradicts RequireMtlsForSecretDelivery is refused with ErrorCode InvalidSecretDelivery.";
        public const string ResponseConflictKeyValuePolicy = "ProtectionInUse (the counts per view in Details), ByokNotConfigured, PolicyVersionMismatch, or SecretDeliveryKindNotAvailable: the project enables no machine credential kind for the chosen machines, or the deployment offers none; or the policy allows a level that it didn't allow before, and this deployment doesn't offer it (FeatureNotOffered) or the plan of the organization doesn't include it (FeatureNotInPlan).";
        public const string GetKeyValuePolicy = "The key/value policy of the project: the allowed levels, the default secret level, the only machines that get secrets (SecretDeliveryKinds; empty: every machine with the scope), which of these can be chosen now (SecretDeliveryOptions), the keys in use, the customer key, the recipients and a re-wrap in progress. RequireMtlsForSecretDelivery is true while SecretDeliveryKinds is not empty, for older clients.";
        public const string SetKeyValuePolicy = "Changes the policy; a missing member keeps its value. SecretDeliveryKinds limits secret values, their reads and writes, to machines with a certificate (Certificate), to federated machines (Federated) or to both; empty gives them to every machine with the scope. RequireMtlsForSecretDelivery is for older clients: alone, true keeps the machines that were chosen or chooses Certificate, and false chooses none. Enabling Hsm creates the project's HSM key, Byok needs a verified customer key, Hyok an enabled recipient. Disabling a level that keys still carry fails with 409 ProtectionInUse. Administrator only.";
        public const string ResponseConfigurationNotFound = "The configuration doesn't exist, or the annotation is deleted (ErrorCode AnnotationDeleted).";
        public const string ResponseConcurrentChange = "The annotations changed concurrently three times in a row (Conflict); try again.";

        // The 409 of the writes that can create a deleted key anew (WriteConsentLimits.EnsureNotRecreated).
        public const string ResponseConcurrentChangeOrDeleted = ResponseConcurrentChange + " Or a client app that writes by a consent of the person would create a deleted annotation anew, and what can still be restored would be lost (AnnotationDeleted); restore it first.";
        public const string ResponsePreconditionFailed = "A JSON Patch test operation did not match the stored document (ErrorCode PatchTestFailed). Reload and retry.";
        public const string ResponseAnnotationPreconditionFailed = "A condition of the write does not hold (ErrorCode AnnotationPreconditionFailed): If-Match names another version, or the annotation does not exist or is deleted; If-None-Match: * and the annotation exists. Read it again and retry.";
        public const string ResponseAnnotationPatchPreconditionFailed = "If-Match names another version of the annotation (ErrorCode AnnotationPreconditionFailed), or a JSON Patch test operation did not match (ErrorCode PatchTestFailed). Read it again and retry.";
        public const string ResponseInternalServerError = "Unexpected error occurred on the service.";

        // The restores of a version of a configuration, a template or a schema (424-221).
        public const string RestoreVersion = "The version whose content becomes the new version, from the list of versions.";
        public const string ResponseVersionRestored = "Outcome Restored: the content of FromVersion is stored as the new version Version. Outcome Unchanged: FromVersion is the current version, or the current version Version has its content, so nothing was written.";
        public const string ResponseVersionRestoreNotFound = "The version was never written or has expired (ErrorCode VersionNotFound).";
        public const string ResponseAnnotationVersionRestoreNotFound = "The version was never written or has expired (ErrorCode VersionNotFound), or the annotation does not exist or was deleted permanently (ErrorCode AnnotationNotFound).";
        public const string ResponseSchemaVersionRestoreBadRequest = "The request is not well formed, or the version is no usable schema (ErrorCode InvalidSchema, ExternalSchemaReference or SchemaValidationTimeout), whatever force is.";
        public const string ResponseDescendantTypeSchemaVersionRestoreBadRequest = "The request is not well formed, the descendant type cannot descend from the annotation key (ErrorCode InvalidKey), or the version is no usable schema (ErrorCode InvalidSchema, ExternalSchemaReference or SchemaValidationTimeout), whatever force is.";
        public const string ResponseConfigurationVersionRestoreConflict = "The version violates the schema (force=true stores it anyway), the annotation is deleted (ErrorCode AnnotationDeleted), or the configuration was changed concurrently too many times (ErrorCode Conflict), and the request can be repeated.";
        public const string ResponseSchemaVersionRestoreConflict = "Stored configurations of the view do not comply with the version (force=true restores it anyway), or the schema was changed concurrently too many times (ErrorCode Conflict), and the request can be repeated.";
        public const string ResponseAnnotationSchemaVersionRestoreConflict = "Stored configurations do not comply with the version (force=true restores it anyway), the annotation is deleted (ErrorCode AnnotationDeleted), or the schema was changed concurrently too many times (ErrorCode Conflict), and the request can be repeated.";
        public const string ResponseTemplateVersionRestoreConflict = "The template was changed concurrently too many times (ErrorCode Conflict), and the request can be repeated.";
        public const string ForceConfigurationRestore = "When true, restore the version even if it violates the schema.";
        public const string ForceSchemaRestore = "When true, restore the version even if stored configurations in the view do not comply.";

        // The security schemes. Whether a machine's kind is accepted also depends on the project's machine authentication
        // policy, which the requirements of an operation cannot say.
        public const string SecureManual = "A bearer token in the Authorization header: a user's token, a client-credentials token of the identity provider, or the Storyteller token a federated machine gets from ExchangeMachineToken.";
        public const string SecureApiKey = "A machine's API key in the Authorization header, the scheme included in the value: 'ApiKey 2s.<base64url(organization:project:machineAccessId)>.<secret>'. The ApiKey and CertificateAndApiKey kinds, when the project's machine authentication policy enables them.";
        public const string SecureMtls = "The machine's client certificate of the TLS handshake. The platform's front end passes it to the API in X-ARR-ClientCert; a client never sets the header itself, except against a local development host that allows it. The Certificate and CertificateAndApiKey kinds, when the project's machine authentication policy enables them. A shared certificate needs apiKey as well, and the key/value policy can give secrets only to machines with a certificate (ErrorCode MtlsRequired).";

        public const string Organization = "Target organization name.";
        public const string Project = "Target project name.";
        public const string View = "The target view inside the project.";
        public const string ContinuationToken = "The continuation token for multi-page queries.";
        public const string IdMachine = "The id of the machine access.";
        public const string AccessPointKey = "The key of the access point: organization, or organization.project.";
        public const string AccountId = "The id of the account: the user's {tid}:{oid} (tenant and object id, lower case) with Entra ID, the user's sub with AuthKit and Keycloak.";
        public const string InvitationId = "The id of the invitation.";
        public const string Key = "The key of the requested annotation.";
        public const string ConditionalRead = "The response carries a weak ETag. Send it back in If-None-Match to get 304 Not Modified without a body while the configuration stays the same.";
        public const string ConditionalResolvedRead = "A document without bindings is not evaluated. A document with bindings is revalidated from the versions of the key/value pairs and annotations it read, without evaluating it, when the serving instance recorded them for the sent ETag; otherwise it is evaluated and may still answer 304. JSON-e, and Key Vault secrets for a caller that may read secrets, are evaluated for every read.";
        public const string ConfigurationComposition = "How the effective configuration is composed, read from the stored documents. Sources lists every merged document once: the configurations of the annotation and its ancestors (Missing when there is none) and the view's templates of their types. Nodes are the calculations of the inheritance graph in the order they finish, the annotation last; a shared ancestor is calculated once per branch, so it has a node per branch. Steps are the merges of the sources in the order of application, and Origins give the step that set each value of Content, by RFC 6901 pointer. Content and Hash are those of the effective read while its cache matches the stored documents. Bindings are not evaluated. The read shows the ancestors' documents and the templates in full, so it needs the whole project: a machine restricted to an annotation is refused (ErrorCode AnnotationRestricted), even for its own annotation.";
        public const string ResponseNotModified = "The configuration is unchanged since the ETag sent in If-None-Match.";
        public const string EntityTag = "Weak entity tag of the configuration, for If-None-Match.";
        public const string IfNoneMatch = "One or more entity tags of earlier reads, or *. The comparison is weak. A header that is not a valid list of entity tags is ignored, and the read answers 200.";
        public const string CacheControlConfigurationRead = "private, no-cache: shared caches do not store the response, and a client revalidates its copy before each use.";
        public const string CacheControlResolvedRead = "no-store when the caller may read secrets, otherwise private, no-cache.";
        public const string AnnotationEntityTag = "Strong entity tag of the annotation's version, for If-Match (a write of only that version) and If-None-Match. It changes with every change of the annotation, also when a child is created or deleted under it.";
        public const string IfMatchAnnotation = "One or more entity tags of reads of the annotation, or *. The write happens only when the annotation exists (is not deleted) and is at one of these versions, or exists for *; otherwise 412. The comparison is strong. A header that is not * or a valid list of entity tags is a 400 (ErrorCode InvalidPrecondition).";
        public const string IfMatchAnnotationPatch = "One or more entity tags of reads of the annotation, or *. The patch is written only when the annotation is at one of these versions (any version for *); otherwise 412 (ErrorCode AnnotationPreconditionFailed). A missing or deleted annotation answers 404 first (AnnotationNotFound, AnnotationDeleted), whatever the header. The comparison is strong. A header that is not * or a valid list of entity tags is a 400 (ErrorCode InvalidPrecondition).";
        public const string IfNoneMatchAnnotation = "*, so the write only creates: a missing or deleted key; 412 when the annotation exists. A list of entity tags refuses those versions. A header that is not * or a valid list of entity tags is a 400 (ErrorCode InvalidPrecondition).";
        public const string SecretsWithheld = "Why the caller's right to read secrets was withheld, one value: mtls-required when the project gives its secrets only to machines with a certificate, and to federated ones when it chose both, and another machine that may read secrets called: one with an API key alone or client credentials, or a federated one when the project chose certificates alone; federation-required when the project gives them only to federated machines and such a machine is not one; actor-restricted when a user who may read secrets acts through an actor that may not reveal them (NoSecretReveal); step-up-required when a user who may read secrets signed in longer ago than Auth:StepUp:MaxAge, or presents a token without a usable sign-in time (auth_time): a new sign-in whose token carries auth_time helps, a refreshed token does not. The secrets then stay unbound, as their @ expressions. Absent otherwise.";

        // The 401 of an operation that needs a recent sign-in of a user: the one of its callers, and the step-up.
        public const string ResponseUnauthorizedStepUp = ResponseUnauthorized + StepUpUnauthorized;

        public const string ResponseUnauthorizedStepUpUserOnly = ResponseUnauthorizedUserOnly + StepUpUnauthorized;

        public const string StepUpUnauthorized = " These have no body. A user whose sign-in is older than Auth:StepUp:MaxAge, or whose token carries no usable sign-in time (auth_time), gets an ErrorResponse with ErrorCode " + ErrorCodes.StepUpRequired + " and Details.MaxAge in seconds, and WWW-Authenticate: Bearer error=\"insufficient_user_authentication\", max_age; sign in again (with max_age) and repeat the request: a new token needs a recent auth_time, a refreshed one does not count (RFC 9470).";

        public const string StepUpChallenge = "With " + ErrorCodes.StepUpRequired + ": Bearer error=\"insufficient_user_authentication\", error_description, and max_age, the seconds a sign-in counts (RFC 9470). Cross-origin browser code cannot read it; the body carries the same max age.";

        // The project settings (access.md, Project settings): a strong tag of their Version, conditions of the writes.
        public const string ProjectSettingsEntityTag = "Strong entity tag of the project settings: their Version in quotes, such as \"7\" (\"0\" before the first write), so a client that cannot read the header (a browser on another origin) builds it from the body of a 200. A 304 has no body: keep the cached body together with its tag. For If-None-Match of a read and If-Match of a write.";
        public const string CacheControlProjectSettings = "private, no-cache: shared caches do not store the response, and a client revalidates its copy before each use.";
        public const string IfNoneMatchProjectSettings = "One or more entity tags of earlier reads, or *. The comparison is weak. A header that is not a valid list of entity tags is ignored, and the read answers 200.";
        public const string IfMatchProjectSettings = "* or one or more entity tags of reads of the settings (their Version in quotes, such as \"7\"). The write happens only when the settings are at one of these versions (* matches any, as the settings always exist); otherwise 412 (ErrorCode SettingsPreconditionFailed, Details.Version is the current version). The comparison is strong, so a weak tag never matches. A header that is not * or a valid list of entity tags is a 400 (ErrorCode InvalidPrecondition), and so is If-None-Match, as the settings always exist.";
        public const string ResponseNotModifiedProjectSettings = "The settings are unchanged since the ETag sent in If-None-Match.";
        public const string ResponseBadRequestProjectSettings = "The settings break a rule of the catalog (ErrorCode InvalidSettings; Details list every problem with its Path, Rule and Message, and Message names the first and their count), or a condition header is not valid (ErrorCode InvalidPrecondition).";
        public const string ResponseBadRequestProjectSettingsPatch = "The body is not JSON or not a JSON object (ErrorCode PatchInvalid), the patched settings break a rule of the catalog (ErrorCode InvalidSettings; Details list every problem with its Path, Rule and Message, and Message names the first and their count), or a condition header is not valid (ErrorCode InvalidPrecondition).";
        public const string ResponsePreconditionFailedProjectSettings = "If-Match names another version of the settings (ErrorCode SettingsPreconditionFailed); Details.Version is the current version. Read them again and retry.";
        public const string ResponseConflictProjectSettings = "The project changed concurrently twice in a row (ErrorCode Conflict); try again.";
        public const string ResponseNotFoundProjectSettings = "The project doesn't exist.";
        public const string ResponseBodyTooLargeProjectSettings = "The request body is larger than 16 KiB (ErrorCode BodyTooLarge).";

        // ?format= of the effective and resolved reads (configuration-formats.md, API).
        public const string ConfigurationFormat = "The representation of the body, in any casing. json, the default (also when empty), is the Configuration model. flat, properties, env and yaml are its Content alone, without the envelope: a JSON object of IConfiguration keys and string values, Spring Boot properties, a .env file or YAML. Each format has its own ETag. Any other value, or the parameter repeated, answers 400 (ErrorCode InvalidQuery).";
        public const string ConfigurationFormatBody = "With format=flat the body is a JSON object of strings (application/json), with properties or env text/plain, with yaml application/yaml.";
        public const string ResponseConfigurationFormatInvalid = "The configuration cannot be written in the requested format (ErrorCode format.<rule>: format.not-an-object, format.empty-name, format.colon-in-name, format.case-collision, format.bracket-in-name, format.array-gap or format.invalid-env-name). Details hold the Format, the Rule and the JSON Path; the message names the path, never a value.";
        public const string ResponseResolvedConfigurationInvalid = "A binding in the configuration cannot be evaluated or exceeds an evaluation limit (ErrorCode binding.evaluation or binding.limit.<kind>), or the resolved configuration cannot be written in the requested format (ErrorCode format.<rule>, with Details as on the effective read).";
        public const string AnnotationType = "The annotation type code (e.g. rst, sbt, usg, cnt, exe, unt, uxe).";
        public const string DiffFormat = "Response format: 'json' (default) for structured hunk model, 'unified' for raw unified diff text.";
        public const string KeyValueKey = "The key of the pair: dot-separated segments of letters, digits and underscores, case-insensitive, at most 128 characters.";
        public const string KeyValueVersion = "The version number of the pair.";
        public const string RecipientId = "The id of the recipient (the JWE kid).";
        public const string ResponseFailedDependency = "The customer's key (Byok) is not available: disabled, deleted or the role was removed (ErrorCode CustomerKeyUnavailable).";
        public const string ResponseNotImplemented = "The protection level is not configured in this deployment (ErrorCode ProtectionNotConfigured).";
        public const string ResponseServiceUnavailable = "The key-encryption key is not reachable right now (ErrorCode KeyEncryptionUnavailable); Retry-After says when to try again.";
        public const string ResponseMtlsRequired = "Secret rights are missing (ErrorCode AccessDenied), " + SecretDeliveryRefused + ", the machine is restricted to an annotation (ErrorCode AnnotationRestricted), or it is one" + MachineKindEnded;

        // The reads of secret values: an actor under NoSecretReveal withholds them from the user it acts for too. Writes
        // are never withheld by an actor, so they keep ResponseMtlsRequired.
        public const string ResponseMtlsRequiredRead = "Secret rights are missing (ErrorCode AccessDenied), " + SecretDeliveryRefused + ", the token acts for the user through an actor that may not reveal secrets (ErrorCode ActorRestricted), the machine is restricted to an annotation (ErrorCode AnnotationRestricted), or it is one" + MachineKindEnded;

        // The 403 of the key/value routes with secret values: the secret rights, the only machines that get secrets, the
        // actor's restriction (reads only), and the machine scopes.
        public const string ResponseMtlsRequiredConfigurationRead = ResponseMtlsRequiredRead + MachineNeedsScope + Scopes.Configuration.Read + ", and " + Scopes.Secrets.Read + " for secret values" + MachineDenied;
        public const string ResponseMtlsRequiredConfigurationWrite = ResponseMtlsRequired + MachineNeedsScope + Scopes.Configuration.Write + ", and " + Scopes.Secrets.Write + " for secret levels" + MachineDenied;
        public const string ResponseMtlsRequiredDeleteKeyValue = ResponseMtlsRequired + MachineNeedsScope + Scopes.Configuration.Write + ", and " + Scopes.Secrets.Write + " for a secret key" + MachineDenied + " A permanent delete is for users with the Administrator role only.";
        public const string ResponseMtlsRequiredKeyValueManage = ResponseMtlsRequired + MachineNeedsScopes + Scopes.Configuration.Write + ", " + Scopes.KeyValue.Manage + " and " + Scopes.Secrets.Write + MachineDenied;
        public const string ResponseMtlsRequiredKeyValueExport = ResponseMtlsRequiredRead + MachineNeedsScopes + Scopes.Configuration.Read + " and " + Scopes.Configuration.Transfer + ", and " + Scopes.Secrets.Read + " to export secrets" + MachineDenied;
        public const string ResponseMtlsRequiredKeyValueImport = ResponseMtlsRequired + MachineNeedsScopes + Scopes.Configuration.Write + " and " + Scopes.Configuration.Transfer + ", and " + Scopes.Secrets.Write + " for secret items" + MachineDenied;
        public const string NoStore = "Responses with a secret value are Cache-Control: no-store.";
        public const string IncludeInactive = "Also the annotations that are not active now: disabled (IsDisabled), scheduled (ValidFrom in the future) and expired (ExpiresAt passed). Default false: only active annotations.";
        public const string IncludeDeleted = "Also the soft-deleted annotations, each with its Deletion. Default false. A deleted annotation that is not active needs includeInactive too.";
        public const string IdExport = "The id of the export.";
        public const string IdImport = "The id of the import.";
        public const string ResponseTransferLimit = "The project already has the maximum of exports and imports in progress (TransferLimit).";
        public const string ResponseTransferForbiddenExport = TransferForbidden + MachineNeedsTransfer + "the read scope of every included kind (" + Scopes.Annotation.Read + " for annotations, " + Scopes.Configuration.Read + " for schemas, templates and configurations); reading an export needs the scopes of the kinds it includes. " + TransferForbiddenNames;
        public const string ResponseTransferForbiddenImport = TransferForbidden + MachineNeedsTransfer + "the scopes of the direct writes of every included kind (" + Scopes.Annotation.Write + " and " + Scopes.Annotation.Manage + " for annotations, " + Scopes.Configuration.Write + " and " + Scopes.Schema.Write + " for schemas, " + Scopes.Configuration.Write + " and " + Scopes.Template.Write + " for templates and " + Scopes.Configuration.Write + " for configurations); reading an import needs the scopes of the kinds it includes. " + TransferForbiddenNames;
        public const string TransferInclude = "The kinds to import, comma-separated and case-insensitive: Annotations, Schemas, Templates, Configurations. Empty means all four. The files of the other kinds are counted as excluded.";
        public const string TransferExisting = "What happens to a document the view already has: Overwrite (default) writes the file as a new version, updates an annotation and re-creates a deleted one; Skip keeps the stored document. An equal document is Unchanged either way.";
        public const string FederatedIssuerName = "The name of the trusted issuer: 1 to 63 lower-case letters, digits or hyphens.";

        // The lifecycle of an organization, a project or a view (access.md, Deletion): a delete opens the restore window
        // (Deletion:RetentionDays), a restore undoes it until the purge starts, and a purge request starts the purge early.
        public const string ConfirmAccessPoint = "The key of the access point once more, as the person typed it to confirm: organization, or organization.project, in lower case. A missing or another value is refused with 400 (ErrorCode ConfirmationRequired).";
        public const string ConfirmView = "The name of the view once more, as the person typed it to confirm, as in the path. A missing or another value is refused with 400 (ErrorCode ConfirmationRequired).";
        public const string DeletionIdQuery = "The id of one deletion of the target (its DeletionId); without it, the latest deletion of the target.";
        public const string IncludeDeletedViews = "Also the deleted views, each with its Deletion (users with the Administrator role only).";
        public const string ResponseConfirmationRequired = "The confirm parameter is missing or names another target (ErrorCode ConfirmationRequired).";
        public const string ResponseForbiddenAccessPointDeletion = ResponseForbiddenUserOnly + " An organization needs its Owner role; a project the Owner role of the project or of its organization.";
        public const string ResponseForbiddenViewDeletion = ResponseForbiddenUserOnly + " A view needs the Administrator role of its project.";
        public const string ResponseAccessPointDeleted = "The deletion: the target is left out of every list and refused at once, and stays restorable until PurgeAfter; then the purge removes it in the background. A repeated delete answers the same deletion.";
        public const string ResponseAccessPointPurgeRequested = "The deletion with PurgeRequestedAt: the purge starts at the next run of the purge (every minute), never earlier than two minutes after the delete. A repeated request, or one after the purge started, answers the deletion as it is.";
        public const string ResponseNotFoundAccessPointDeletion = "The access point doesn't exist or was purged (NotFound), or the organization of the project is deleted (ErrorCode OrganizationDeleted; Details hold its deletion).";
        public const string ResponseNotFoundViewDeletion = "The project or the view doesn't exist or was purged (NotFound), or the organization or the project is deleted (ErrorCode OrganizationDeleted or ProjectDeleted; Details hold its deletion).";

        private const string NotOfferedKind = "this deployment doesn't offer the credential kind (ErrorCode FeatureNotOffered)";
        private const string NotInPlanKind = " the plan of the organization doesn't include it (ErrorCode FeatureNotInPlan)";

        // The parts the 403 descriptions above are built from.
        private const string SecretDeliveryRefused = "the project gives its secrets only to other machines: those with a certificate, or these and federated ones (ErrorCode MtlsRequired), or only federated ones (ErrorCode FederationRequired)";
        private const string MachineKindEnded = " whose credential kind the plan of its organization doesn't include any more (ErrorCode FeatureNotInPlan).";
        private const string MachineNeedsScope = " A machine needs the scope ";
        private const string MachineNeedsScopes = " A machine needs the scopes ";
        private const string MachineDenied = " (AccessDenied).";
        private const string MetadataForbidden = "The caller is authenticated, but its role on the project does not allow the operation (ErrorCode AccessDenied), or it is a machine" + MachineKindEnded;
        private const string MachineNeedsTransfer = " A machine needs no role but the scope " + Scopes.Configuration.Transfer + " and ";
        private const string TransferForbidden = "The user's role on the project is below Administrator, or a scope of the machine is missing (AccessDenied), or the machine is restricted to an annotation (AnnotationRestricted) or one" + MachineKindEnded;
        private const string TransferForbiddenNames = "Users need no data scopes, only the Administrator role. The message names the missing role or scope.";
    }

    public static class Errors
    {
        public const string InvalidMachineId = "Invalid machine id.";
    }

    public static class Methods
    {
        public const string Get = "get";
        public const string Post = "post";
        public const string Put = "put";
        public const string Patch = "patch";
        public const string Delete = "delete";
    }

    public static class ContentTypes
    {
        public const string Json = "application/json";
        public const string PlainText = "text/plain";
        public const string Yaml = "application/yaml";
        public const string Zip = "application/zip";
        public const string FormUrlEncoded = "application/x-www-form-urlencoded";
        public const string MergePatch = "application/merge-patch+json";
        public const string JsonPatch = "application/json-patch+json";
    }

    public static class SecuritySchemas
    {
        public const string Manual = "manual";
        public const string Integrated = "integrated";
        public const string ApiKey = "apiKey";
        public const string Mtls = "mtls";
    }

    public static class Others
    {
        public const string JWT = nameof(JWT);
    }
}

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Federation;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.Json;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Audit;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using _42.Platform.Storyteller.KeyValues.Usage;
using _42.Platform.Storyteller.Transferring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

using JsonConverter = Newtonsoft.Json.JsonConverter;

namespace _42.Platform.Storyteller;

public static class EntryPoint
{
    public static IServiceCollection AddCosmosDbAnnotations(this IServiceCollection services, IConfiguration configuration, string? connectionName = null)
    {
        services.Configure<CosmosDbOptions>(options =>
        {
            configuration.GetSection(CosmosDbOptions.SectionName).Bind(options);

            if (!string.IsNullOrWhiteSpace(connectionName))
            {
                var connectionString = configuration.GetConnectionString(connectionName);

                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    options.Connection = connectionString;
                }
            }

            if (string.IsNullOrWhiteSpace(options.Connection))
            {
                options.Connection = configuration.GetConnectionString("cosmos") ?? string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(options.Connection)
                && (options.Connection.Contains("localhost") || options.Connection.Contains("127.0.0.1")))
            {
                options.ShouldAcceptAnyCertificate ??= true;
            }
        });

        services.Configure<JsonSerializerOptions>(options =>
        {
            options.PropertyNamingPolicy = new NoChangeNamingPolicy();
            options.Converters.Add(new JsonStringEnumConverter());
            options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            options.PropertyNameCaseInsensitive = true;
            options.AllowTrailingCommas = true;
        });

        services.Configure<JsonSerializerSettings>(settings =>
        {
            settings.ContractResolver = new DefaultContractResolver
            {
                NamingStrategy = new DefaultNamingStrategy(),
                IgnoreSerializableAttribute = true,
            };
            settings.Converters = new List<JsonConverter>
            {
                new StringEnumConverter(new DefaultNamingStrategy(), true),
            };
            settings.NullValueHandling = NullValueHandling.Ignore;
            settings.ObjectCreationHandling = ObjectCreationHandling.Replace;
            settings.ConstructorHandling = ConstructorHandling.AllowNonPublicDefaultConstructor;
            settings.MissingMemberHandling = MissingMemberHandling.Ignore;
            settings.DateFormatHandling = DateFormatHandling.IsoDateFormat;
            settings.DateTimeZoneHandling = DateTimeZoneHandling.RoundtripKind;
            settings.Formatting = Formatting.None;
            settings.DefaultValueHandling = DefaultValueHandling.Include;
            settings.TypeNameHandling = TypeNameHandling.None;
        });

        services.AddSingleton<JsonSerializationSettingsService>();
        services.AddSingleton<IJsonSerializationSettingsRegistry>(
            p => p.GetRequiredService<JsonSerializationSettingsService>());
        services.AddSingleton<IJsonSerializationSettingsProvider>(
            p => p.GetRequiredService<JsonSerializationSettingsService>());

        services.AddSingleton<ICosmosClientProvider, CosmosClientProvider>();
        services.AddSingleton<IContainerFactory, ContainerFactory>();
        services.AddSingleton<IContainerRepositoryProvider, ContainerRepositoryProvider>();

        // The organizations that exist: their access points in core, since their data shares one container.
        services.AddSingleton<CosmosOrganizationCatalog>();

        services.AddSingleton<IApiKeyHashStore, CosmosMergedApiKeyHashStore>();
        services.AddSingleton<ICertificateAuthorityStore, CosmosCertificateAuthorityStore>();
        services.AddSingleton<IMachineAuthenticationPolicyStore, CosmosMachineAuthenticationPolicyStore>();
        services.AddSingleton<ICertificateRenewalService, CosmosCertificateRenewalService>();
        services.AddSingleton<ISharedCertificateStore, CosmosSharedCertificateStore>();

        // Workload identity federation (AddFederatedMachineAccess keeps these and adds in-memory ones only without them).
        services.AddSingleton<IFederatedIssuerStore, CosmosFederatedIssuerStore>();
        services.AddSingleton<ITokenSigningKeyStore, CosmosTokenSigningKeyStore>();

        // Annotations: soft-deleted ones expire after the retention, every change is audited within a size limit.
        services.AddOptions<AnnotationOptions>()
            .Bind(configuration.GetSection(AnnotationOptions.SectionName))
            .Validate(
                options => options.DeletedRetentionDays is >= AnnotationOptions.MinDeletedRetentionDays and <= AnnotationOptions.MaxDeletedRetentionDays,
                $"{AnnotationOptions.SectionName}:{nameof(AnnotationOptions.DeletedRetentionDays)} must be between {AnnotationOptions.MinDeletedRetentionDays} and {AnnotationOptions.MaxDeletedRetentionDays}.");
        services.AddOptions<AnnotationAuditOptions>()
            .Bind(configuration.GetSection(AnnotationAuditOptions.SectionName))
            .Validate(
                options => options.MaxDocumentBytes is >= 1024 and <= AnnotationAuditOptions.MaxAllowedDocumentBytes && options.MaxValueLength >= 1,
                $"{AnnotationAuditOptions.SectionName}:{nameof(AnnotationAuditOptions.MaxDocumentBytes)} must be between 1 KiB and 1.5 MiB, and {nameof(AnnotationAuditOptions.MaxValueLength)} positive.");
        services.AddSingleton(provider => new AnnotationItemSerializer(
            provider.GetRequiredService<IOptions<JsonSerializerOptions>>().Value,
            provider.GetRequiredService<IOptions<JsonSerializerSettings>>().Value));
        services.AddSingleton<AnnotationAuditStore>();

        // Schemas: reading one and checking a document against it are bounded in time.
        services.AddOptions<ConfigurationSchemaOptions>()
            .Bind(configuration.GetSection(ConfigurationSchemaOptions.SectionName))
            .Validate(
                options => options.PatternMatchTimeout >= ConfigurationSchemaOptions.MinPatternMatchTimeout
                    && options.PatternMatchTimeout <= ConfigurationSchemaOptions.MaxPatternMatchTimeout
                    && options.CheckBudget >= ConfigurationSchemaOptions.MinCheckBudget
                    && options.CheckBudget <= ConfigurationSchemaOptions.MaxCheckBudget,
                $"{ConfigurationSchemaOptions.SectionName}:{nameof(ConfigurationSchemaOptions.PatternMatchTimeout)} must be between 10 ms and 10 s, and {nameof(ConfigurationSchemaOptions.CheckBudget)} between 1 s and 5 min.")
            .ValidateOnStart();

        // The access audit: every access change writes its record in its own batch; the records expire after the retention.
        services.AddOptions<AccessAuditOptions>()
            .Bind(configuration.GetSection(AccessAuditOptions.SectionName))
            .Validate(
                options => options.RetentionDays is >= AccessAuditOptions.MinRetentionDays and <= AccessAuditOptions.MaxRetentionDays,
                $"{AccessAuditOptions.SectionName}:{nameof(AccessAuditOptions.RetentionDays)} must be between {AccessAuditOptions.MinRetentionDays} and {AccessAuditOptions.MaxRetentionDays}.")
            .ValidateOnStart();
        services.AddSingleton<AccessAuditRecords>();
        services.AddSingleton<IAccessAuditLog, CosmosAccessAuditLog>();

        // Deleting organizations, projects and views: the restore window and the purge's budget, checked on start; the
        // one reader of "deleted" for the gate and every background writer, and the lifecycle (delete, restore, purge
        // request, the receipts and the previews).
        services.AddDeletionOptions(configuration);
        services.AddSingleton<IDeletionStateReader, CosmosDeletionStateReader>();
        services.AddSingleton<IDeletionService, CosmosDeletionService>();

        // The purge the timer runs every minute: the key-encryption key erasers of the levels, the invitation sender and
        // the archive storage are the host's, the archives optional.
        services.AddSingleton<IDeletionWorker, DeletionWorker>();

        services.AddSingleton<IAccessService, CosmosAccessService>();

        // The settings of a project, on its access point; their changes go to the project's audit trail.
        services.AddSingleton<IProjectSettingsService, CosmosProjectSettingsService>();

        services.AddSingleton<IAnnotationService, CosmosAnnotationService>();
        services.AddSingleton<IConfigurationService, CosmosConfigurationService>();
        services.AddSingleton<IConfigurationSchemaService, CosmosConfigurationSchemaService>();
        services.AddSingleton<IConfigurationTemplateService, CosmosConfigurationTemplateService>();
        services.AddSingleton<IViewService, CosmosViewService>();

        // The bulk create of annotations (DbCreator's data sets): the annotation service holds no state, so a second
        // instance of it is as good as the first.
        services.AddSingleton<IAnnotationBulkWriter, CosmosAnnotationService>();

        // Key/value pairs: the Key Vault providers of the protection levels are added by the deployment.
        services.AddOptions<KeyValueOptions>()
            .Bind(configuration.GetSection(KeyValueOptions.SectionName))
            .Validate(KeyValueOptions.HasValidDisabledProtections, KeyValueOptions.DisabledProtectionsMessage)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<KeyValueOptions>>(new EnumListValidator<KeyValueOptions, KeyValueProtection>(
            configuration.GetSection($"{KeyValueOptions.SectionName}:{nameof(KeyValueOptions.DisabledProtections)}")));

        services.TryAddDeploymentAvailability();

        // The plans of the organizations (section Plans, off by default), read from the operator's project.
        services.AddSingleton<IOrganizationPlanSource, CosmosOrganizationPlanSource>();
        services.AddOrganizationPlans(configuration);
        services.TryAddSingleton<IValueProtector, EnvelopeValueProtector>();
        services.AddSingleton<IKeyValueService, CosmosKeyValueService>();
        services.AddSingleton<IKeyValuePolicyStore, CosmosKeyValuePolicyStore>();
        services.AddSingleton<IKeyValuePolicyService, CosmosKeyValuePolicyService>();
        services.AddSingleton<IKeyValueMaintenanceService, CosmosKeyValueMaintenanceService>();
        services.AddSingleton<IKeyValueAuditLog, CosmosKeyValueAuditLog>();
        services.AddSingleton<IKeyValueUsageRecorder, KeyValueUsageRecorder>();
        services.AddSingleton<IKeyValueUsageStore, CosmosKeyValueUsageStore>();
        services.AddSingleton<IKeyValueUsageService, CosmosKeyValueUsageService>();

        // The certificates of the machines, from the machine documents, so every instance recognizes them.
        services.AddSingleton<IClientCertificateStore, CosmosClientCertificateStore>();
        // Export and import jobs. The service is added by AddViewTransfers, the archives and the queue
        // by Backend.AzureStorage.
        services.AddSingleton<IViewTransferStore, CosmosViewTransferStore>();

        // Invitations: the identity provider may replace the sender (AuthKit sends the email through WorkOS).
        services.Configure<InvitationOptions>(configuration.GetSection(InvitationOptions.SectionName));
        services.TryAddSingleton<IInvitationSender, NoopInvitationSender>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddTransient<IInvitationService, CosmosInvitationService>();

        // What the persons let client apps write; read before every write it may allow.
        services.AddSingleton<IWriteConsentService, CosmosWriteConsentService>();

        services.AddMemoryCache();

        return services;
    }
}

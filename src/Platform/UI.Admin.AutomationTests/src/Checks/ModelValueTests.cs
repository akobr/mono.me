using System.Text.Json.Nodes;
using _42.Platform.UI.Admin.AutomationTests.Tests.Access;
using _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;
using _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;
using _42.Platform.UI.Admin.AutomationTests.Tests.Graph;
using _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;
using _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;
using _42.Platform.UI.Admin.AutomationTests.Tests.Monitoring;
using _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;
using _42.Platform.UI.Admin.AutomationTests.Tests.Projects;
using _42.Platform.UI.Admin.AutomationTests.Tests.Settings;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The rules of the model values (ModelValue): each refuses a value that somebody could write into the JSON, and that the
// test would pass with, or fail with as if the product were wrong. The model is the committed one with this value in it;
// that the committed models keep the rules is TheModelsOfTheAssembly_MatchTheirTests. Plain TUnit tests, no target.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class ModelValueTests
{
    // path: the value in the model, its names joined by '.'; json: the value that the rule refuses.
    [Test]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors), "leadingDigit", "\"first.key\"")]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors), "leadingDigit", "\"1st-key\"")]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors), "hyphen", "\"db.password\"")]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors), "hyphen", "\"2nd-key\"")]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors), "emptySegment", "\"a.b\"")]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors), "emptySegment", "\"1a..b\"")]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors), "tooLongKeyLength", "128")]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors), "tooLongKeyLength", "5000")]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors), "tooLongValueLength", "24576")]
    [Arguments(typeof(KeyValueCreateTests), nameof(KeyValueCreateTests.KeyValues_NewKeyExistingName_ShowsKeyError), "newValue", "\"<a>\"")]
    [Arguments(typeof(KeyValueSecretTests), nameof(KeyValueSecretTests.KeyValues_SetNewSecretValue_SavesAndMakesPublic), "newValue", "\"<s1>\"")]
    [Arguments(typeof(KeyValueSecretTests), nameof(KeyValueSecretTests.KeyValues_SetNewSecretValue_SavesAndMakesPublic), "publicValue", "\"<s2>\"")]
    [Arguments(typeof(KeyValueSecretTests), nameof(KeyValueSecretTests.KeyValues_ChangeProtectionToHsm_KeepsValue), "newLevel", "\"Standard\"")]
    [Arguments(typeof(KeyValueSecretTests), nameof(KeyValueSecretTests.KeyValues_ChangeProtectionToHsm_KeepsValue), "newLevel", "\"BYOK\"")]
    [Arguments(typeof(KeyValueDetailTests), nameof(KeyValueDetailTests.KeyValues_ConcurrentChange_OffersReloadOrOverwrite), "theirs", "\"<a>\"")]
    [Arguments(typeof(KeyValueDetailTests), nameof(KeyValueDetailTests.KeyValues_ConcurrentChange_OffersReloadOrOverwrite), "draft", "\"<b>\"")]
    [Arguments(typeof(KeyValueDetailTests), nameof(KeyValueDetailTests.KeyValues_ConcurrentChange_OffersReloadOrOverwrite), "theirsAgain", "\"<b>\"")]
    [Arguments(typeof(KeyValueDetailTests), nameof(KeyValueDetailTests.KeyValues_EditPublicValue_SavesNewVersions), "second", "\"<v1>\"")]
    [Arguments(typeof(KeyValueDetailTests), nameof(KeyValueDetailTests.KeyValues_EditPublicValue_SavesNewVersions), "third", "\"<v2>\"")]
    [Arguments(typeof(KeyValueRoleTests), nameof(KeyValueRoleTests.KeyValues_Contributor_CreatesPublicKeysOnly), "newValue", "\"<v>\"")]
    [Arguments(typeof(KeyValueRoleTests), nameof(KeyValueRoleTests.KeyValues_Contributor_CreatesPublicKeysOnly), "passwordLine", "\"<env>__REGION=x\"")]
    [Arguments(typeof(KeyValueRoleTests), nameof(KeyValueRoleTests.KeyValues_Contributor_CreatesPublicKeysOnly), "passwordLine", "\"<env>__HOST=PASSWORD\"")]
    [Arguments(typeof(ModelingSchemaTests), nameof(ModelingSchemaTests.Schemas_VersionsAndDelete_KeepHistoryToRestore), "schemas.v2", """{"type": "object", "properties": {"limit": {"maximum": 5, "type": "number"}}}""")]
    [Arguments(typeof(ModelingTemplateTests), nameof(ModelingTemplateTests.Templates_CreateEditAndDelete_KeepsVersions), "v2", """{"owner": "at-<run>", "retries": 2}""")]
    [Arguments(typeof(ModelingTemplateTests), nameof(ModelingTemplateTests.Templates_ConcurrentChange_OpensConflictDialog), "draft", """{"retries": 2}""")]
    [Arguments(typeof(ModelingTemplateTests), nameof(ModelingTemplateTests.Templates_ConcurrentChange_OpensConflictDialog), "elsewhere", """[{"retries": 9}]""")]
    [Arguments(typeof(ModelingTemplateTests), nameof(ModelingTemplateTests.Templates_ConcurrentChange_OpensConflictDialog), "elsewhere", """[{"retries": 9}, {"retries": 5}]""")]
    [Arguments(typeof(ModelingTemplateTests), nameof(ModelingTemplateTests.Templates_ConcurrentChange_OpensConflictDialog), "elsewhere", """[{"retries": 9}, {"retries": 9}]""")]
    [Arguments(typeof(SignInTests), nameof(SignInTests.SignIn_LoginPage_HandlesReturnPathAndErrors), "foreignReturnTo", "\"https://evil.example\"")]
    [Arguments(typeof(SignInTests), nameof(SignInTests.SignIn_LoginPage_HandlesReturnPathAndErrors), "disguisedReturnTo", "\"//evil.example\"")]
    [Arguments(typeof(SignInTests), nameof(SignInTests.Onboarding_NewUser_CreatesFirstOrganization), "description", "\"<description>\"")]
    [Arguments(typeof(InvitationTests), nameof(InvitationTests.Invitations_TypedList_SendsOneRoleAndExpiry), "typed", "\"<a> <b>,<c>\"")]
    [Arguments(typeof(InvitationTests), nameof(InvitationTests.Invitations_TypedList_SendsOneRoleAndExpiry), "role", "\"Reader\"")]
    [Arguments(typeof(InvitationTests), nameof(InvitationTests.Invitations_TypedList_SendsOneRoleAndExpiry), "expiresInDays", "7")]
    [Arguments(typeof(InvitationTests), nameof(InvitationTests.Invitations_PastedListToOrganization_SendsEach), "pasted", "\"<a>, <b>\"")]
    [Arguments(typeof(InvitationTests), nameof(InvitationTests.Invitations_PastedListToOrganization_SendsEach), "pasted", "\"<a>, <b>, <a>\"")]
    [Arguments(typeof(InvitationTests), nameof(InvitationTests.Invitations_PastedListToOrganization_SendsEach), "pasted", """ "\"First One\" <<a>>, \"Second Two\" <<b>>, <a>" """)]
    [Arguments(typeof(FederationTests), nameof(FederationTests.Federation_EditRules_SavesAndValidates), "changedSubject", "\"repo:ui-tests/<repository>:environment:production\"")]
    [Arguments(typeof(MachineCertificateTests), nameof(MachineCertificateTests.Certificates_CertificateMachine_DownloadsPfx), "certificateLifetimeDays", "365")]
    [Arguments(typeof(MachineCertificateTests), nameof(MachineCertificateTests.Certificates_CertificateMachine_DownloadsPfx), "certificateLifetimeDays", "1000")]
    [Arguments(typeof(MachineCertificateTests), nameof(MachineCertificateTests.Certificates_IssueSharedCertificate_DownloadsAndRevokes), "lifetimeDays", "90")]
    [Arguments(typeof(AiAppTests), nameof(AiAppTests.AiApps_LinkOfAnApp_AllowedForTheChosenTime), "duration", "\"1 day\"")]
    [Arguments(typeof(AiAppTests), nameof(AiAppTests.AiApps_TypedCode_IsCheckedAndCanBeRefused), "regrouped", "\"482-915-037\"")]
    [Arguments(typeof(AiAppTests), nameof(AiAppTests.AiApps_StaleSignIn_IsConfirmedFirst), "duration", "\"1 day\"")]
    [Arguments(typeof(AnnotationFormTests), nameof(AnnotationFormTests.AnnotationForm_TitleAndMarkdown_SaveAndPreviewSafely), "description", "\"## Endpoints\\n\\n- api\\n- web\\n\\n<b>bold</b> [ok](https://example.com)\"")]
    [Arguments(typeof(AnnotationFormTests), nameof(AnnotationFormTests.AnnotationForm_FieldLimits_BlockSave), "tooLongTitleLength", "500")]
    [Arguments(typeof(AnnotationFormTests), nameof(AnnotationFormTests.AnnotationForm_FieldLimits_BlockSave), "titleLength", "199")]
    [Arguments(typeof(AnnotationFormTests), nameof(AnnotationFormTests.AnnotationForm_FieldLimits_BlockSave), "tooLongDescriptionLength", "20000")]
    [Arguments(typeof(AnnotationFormTests), nameof(AnnotationFormTests.AnnotationForm_FieldLimits_BlockSave), "descriptionLength", "9001")]
    [Arguments(typeof(AnnotationFormTests), nameof(AnnotationFormTests.AnnotationForm_DisabledAndDates_DriveStatus), "activeFilter", "\"key:sbt.<s>\"")]
    [Arguments(typeof(AnnotationFormTests), nameof(AnnotationFormTests.AnnotationForm_DisabledAndDates_DriveStatus), "expiredFilter", "\"key:sbt.<x> is:expired\"")]
    [Arguments(typeof(AnnotationFormTests), nameof(AnnotationFormTests.AnnotationForm_Values_TypedRowsAndDuplicates), "filter", "\"key:sbt.<s>\"")]
    [Arguments(typeof(AnnotationBulkCreateTests), nameof(AnnotationBulkCreateTests.BulkCreate_ReviewProblems_BlockUntilRemoved), "tooManyKeys", "1000")]
    [Arguments(typeof(AnnotationBulkCreateTests), nameof(AnnotationBulkCreateTests.BulkCreate_ReviewProblems_BlockUntilRemoved), "invalid", """["<a>..<b>"]""")]
    [Arguments(typeof(AnnotationCreateTests), nameof(AnnotationCreateTests.NewAnnotation_InvalidOrExistingKey_DisablesCreate), "filter", "\"key:cnt.<x>\"")]
    [Arguments(typeof(AnnotationFilterTests), nameof(AnnotationFilterTests.AnnotationFilter_Qualifiers_NarrowTheCatalog), "terms.key", "\"key:exe.<s>.\"")]
    [Arguments(typeof(AnnotationFilterTests), nameof(AnnotationFilterTests.AnnotationFilter_Qualifiers_NarrowTheCatalog), "terms.responsibility", "\"<r>\"")]
    [Arguments(typeof(AnnotationFilterTests), nameof(AnnotationFilterTests.AnnotationFilter_Qualifiers_NarrowTheCatalog), "terms.context", "\"<c1>\"")]
    [Arguments(typeof(AnnotationFilterTests), nameof(AnnotationFilterTests.AnnotationFilter_Qualifiers_NarrowTheCatalog), "terms.unit", "\"<u>\"")]
    [Arguments(typeof(AnnotationFilterTests), nameof(AnnotationFilterTests.AnnotationFilter_Qualifiers_NarrowTheCatalog), "terms.text", "\"context:<c2>\"")]
    [Arguments(typeof(AnnotationDetailTests), nameof(AnnotationDetailTests.AnnotationDetail_Lineage_LinksAncestorsAndDescendants), "executions", """["exe.<s>.<r>.<c2>"]""")]
    [Arguments(typeof(ConfigurationConflictTests), nameof(ConfigurationConflictTests.Configurations_ConcurrentChange_ReloadTakesTheirs), "mine", """{"count": 1}""")]
    [Arguments(typeof(ConfigurationConflictTests), nameof(ConfigurationConflictTests.Configurations_ConcurrentChange_ReloadTakesTheirs), "theirs", """{"count": 2}""")]
    [Arguments(typeof(ConfigurationCreateTests), nameof(ConfigurationCreateTests.Configurations_DeleteOwn_NeedsTypedKey), "filter", "\"key:<ky>\"")]
    [Arguments(typeof(ConfigurationSchemaFormTests), nameof(ConfigurationSchemaFormTests.Configurations_SchemaForm_SavesValue), "document", "{ \"retries\": 4, \"enabled\": false }")]
    [Arguments(typeof(ConfigurationSchemaFormTests), nameof(ConfigurationSchemaFormTests.Configurations_SchemaForm_SavesValue), "document", "{ \"retries\": 4 }")]
    [Arguments(typeof(SettingsPreferencesTests), nameof(SettingsPreferencesTests.Preferences_ChangeAndReset_RestoresDefaults), "rowDensity", "\"Compact\"")]
    [Arguments(typeof(SettingsPreferencesTests), nameof(SettingsPreferencesTests.Preferences_ChangeAndReset_RestoresDefaults), "documentFormat", "\"JSON\"")]
    [Arguments(typeof(SettingsPreferencesTests), nameof(SettingsPreferencesTests.Preferences_ChangeAndReset_RestoresDefaults), "annotationEditing", "\"Form\"")]
    [Arguments(typeof(SettingsPreferencesTests), nameof(SettingsPreferencesTests.Preferences_PersonalDateFormat_WinsOverProject), "projectFormat", "\"yyyy-mm-dd\"")]
    [Arguments(typeof(SettingsPreferencesTests), nameof(SettingsPreferencesTests.Preferences_PersonalDateFormat_WinsOverProject), "personalFormat", "\"dd.mm.yyyy\"")]
    [Arguments(typeof(SettingsPreferencesTests), nameof(SettingsPreferencesTests.Preferences_PersonalTypeName_WinsOverProject), "projectName", "\"Execution\"")]
    [Arguments(typeof(SettingsPreferencesTests), nameof(SettingsPreferencesTests.Preferences_PersonalTypeName_WinsOverProject), "personalName", "\"Job\"")]
    [Arguments(typeof(SettingsSharedTests), nameof(SettingsSharedTests.Settings_DateFormat_ChangesShownDates), "projectFormat", "\"yyyy-mm-dd\"")]
    [Arguments(typeof(SettingsSharedTests), nameof(SettingsSharedTests.Settings_ResetTypes_RestoresBuiltInNames), "nameLength", "40")]
    [Arguments(typeof(SettingsMachineAuthenticationTests), nameof(SettingsMachineAuthenticationTests.MachinePolicy_ChangeKindsAndLifetime_IsKept), "defaultKind", "\"ApiKey\"")]
    [Arguments(typeof(SettingsMachineAuthenticationTests), nameof(SettingsMachineAuthenticationTests.MachinePolicy_ChangeKindsAndLifetime_IsKept), "defaultKind", "\"Federated\"")]
    [Arguments(typeof(SettingsMachineAuthenticationTests), nameof(SettingsMachineAuthenticationTests.MachinePolicy_ChangeKindsAndLifetime_IsKept), "certificateLifetimeDays", "365")]
    [Arguments(typeof(SettingsProjectTests), nameof(SettingsProjectTests.Settings_SaveDescription_ShowsOnOrganizationOverview), "refused", "1000")]
    [Arguments(typeof(SettingsProjectTests), nameof(SettingsProjectTests.Settings_SaveDescription_ShowsOnOrganizationOverview), "saved", "499")]
    [Arguments(typeof(SettingsKeysRecipientsTests), nameof(SettingsKeysRecipientsTests.Recipients_AddDisableRemove_RefusesInvalidKeys), "recipient.keyBits", "2048")]
    [Arguments(typeof(SettingsKeysRecipientsTests), nameof(SettingsKeysRecipientsTests.Recipients_AddDisableRemove_RefusesInvalidKeys), "shortKeyBits", "3072")]
    [Arguments(typeof(OrganizationTests), nameof(OrganizationTests.Organization_CreateInvalid_ShowsFieldErrors), "malformedName", "\"bad-name\"")]
    [Arguments(typeof(OrganizationTests), nameof(OrganizationTests.Organization_CreateInvalid_ShowsFieldErrors), "reservedProject", "\"orgs\"")]
    [Arguments(typeof(OrganizationTests), nameof(OrganizationTests.Organization_CreateInvalid_ShowsFieldErrors), "descriptionLength", "500")]
    [Arguments(typeof(ProjectTests), nameof(ProjectTests.Project_CreateInvalid_ShowsFieldErrors), "malformedName", "\" bad-name \"")]
    [Arguments(typeof(ProjectTests), nameof(ProjectTests.Project_CreateInvalid_ShowsFieldErrors), "reservedName", "\"orgs\"")]
    [Arguments(typeof(ProjectTests), nameof(ProjectTests.Project_CreateInvalid_ShowsFieldErrors), "descriptionLength", "500")]
    [Arguments(typeof(ProjectViewTests), nameof(ProjectViewTests.Views_CreateInvalid_ShowsNameErrors), "malformedName", "\"bad-name\"")]
    [Arguments(typeof(ProjectViewTests), nameof(ProjectViewTests.Views_CreateInvalid_ShowsNameErrors), "reservedName", "\"staging\"")]
    [Arguments(typeof(ProjectViewTests), nameof(ProjectViewTests.Views_CreateInvalid_ShowsNameErrors), "existingName", "\"other\"")]
    [Arguments(typeof(NavigationMenuTests), nameof(NavigationMenuTests.Navigation_AdministratorMenu_ListsEveryEntryUnlocked), "search", "\"Schemas\"")]
    [Arguments(typeof(NavigationMenuTests), nameof(NavigationMenuTests.Navigation_ContributorMenu_HidesAdministration), "administratorTab", "\"Export and Import\"")]
    [Arguments(typeof(NavigationMenuTests), nameof(NavigationMenuTests.Navigation_ReaderMenu_LocksEditingSections), "administratorTab", "\"Export and Import\"")]
    [Arguments(typeof(GraphNodeDetailTests), nameof(GraphNodeDetailTests.GraphDetail_UnknownKeyAndOldTabs_ShowNotFoundAndRedirect), "fromVersion", "2")]
    [Arguments(typeof(ModelingSchemaTests), nameof(ModelingSchemaTests.Schemas_InvalidDocument_BlocksSaveUntilFixed), "change", """{"from": "integer", "to": "number"}""")]
    [Arguments(typeof(NavigationRoutingTests), nameof(NavigationRoutingTests.PageMemory_ReturnToSection_RestoresItsFilter), "configurationsFilter", "\"key:<a>\"")]
    [Arguments(typeof(NavigationShortcutTests), nameof(NavigationShortcutTests.Shortcuts_GoTo_OpenSectionsOfLastView), "filter", "\"ga\"")]
    [Arguments(typeof(MonitorAuditTests), nameof(MonitorAuditTests.MonitorAudit_ApplyFilters_NarrowsEvents), "toDaysAgo", "0")]
    [Arguments(typeof(MonitorAuditTests), nameof(MonitorAuditTests.MonitorAudit_ApplyFilters_NarrowsEvents), "toDaysAgo", "7")]
    [Arguments(typeof(MonitorAuditTests), nameof(MonitorAuditTests.MonitorAudit_ApplyFilters_NarrowsEvents), "fromDaysAgo", "7")]
    [Arguments(typeof(MonitorAuditTests), nameof(MonitorAuditTests.MonitorAudit_ProjectSecretChanges_AreRecorded), "recipient.keyBits", "2048")]
    [Arguments(typeof(MonitorTests), nameof(MonitorTests.Monitor_OpenOldLinks_OpensTheirTabs), "unknownTab", "\"usage\"")]
    [Arguments(typeof(MonitorTests), nameof(MonitorTests.MonitorUsage_ChangeRange_ShowsReportOfRange), "monthsAgo", "0")]
    [Arguments(typeof(MonitorTests), nameof(MonitorTests.MonitorUsage_ChangeRange_ShowsReportOfRange), "daysBeforeFrom", "0")]
    public async Task AModel_RefusesAValueItsTestCannotCheck(Type testClass, string test, string path, string json)
    {
        var committed = ScenarioModels.Find(testClass)!.VariantsOf(test)[0];
        var model = JsonNode.Parse(committed.Model.GetRawText())!.AsObject();
        var names = path.Split('.');
        var parent = names[..^1].Aggregate(model, (node, name) => node[name]!.AsObject());
        await Assert.That(parent.ContainsKey(names[^1])).IsTrue().Because($"{path} is a value of {committed.DisplayName}");
        parent[names[^1]] = JsonNode.Parse(json);
        model["$name"] = committed.Name;

        var file = new JsonObject { [test] = new JsonArray(model) };
        var variant = ScenarioModels.Parse(file.ToJsonString(), $"{testClass.Name}.json").VariantsOf(test)[0];
        var refusal = Assert.Throws<ScenarioModelException>(() => variant.Bind(testClass.GetMethod(test)!.GetParameters()[0].ParameterType));

        await Assert.That(refusal.Problems[0]).StartsWith($"{testClass.Name}.json: {test}[0] ({committed.Name}): ");
        await Assert.That(refusal.Problems[0]).Contains($" refused the model: ArgumentException: {names[^1]} must ");
    }
}

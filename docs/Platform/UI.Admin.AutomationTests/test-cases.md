# Test Cases of the Admin UI

The functional test cases of the admin UI in Testiny project `2SP` (id 1) and the automated test of each, in `src/Platform/UI.Admin.AutomationTests/src/Tests/`. Every case has type Functional, status Ready for Test and automation Automated. Each Testiny folder is a folder of `Tests/`, and each sub-folder is a test class. The case's steps are in Testiny and in the plan [2026-11-02 Initial Test Cases of the Admin UI and Their Automation](specs/2026-11-02%20Initial%20Test%20Cases%20of%20the%20Admin%20UI%20and%20Their%20Automation.md), which also lists what is not automated and why; the steps of the cases of the onboarding wizard (ACC-SGN-06 to ACC-SGN-13) are in section 6 of the plan [2026-11-15 Onboarding Wizard with EU Hosting, Security and the Exhibition](../ui.admin/specs/2026-11-15%20Onboarding%20Wizard%20with%20EU%20Hosting,%20Security%20and%20the%20Exhibition.md), and the steps of joining and leaving the exhibition and a project after onboarding (ORG-ORG-03, ORG-ORG-04 and ACC-MEM-05 to ACC-MEM-07) in section 5 of the plan [2026-11-22 Join or Leave the Exhibition After Onboarding](../ui.admin/specs/2026-11-22%20Join%20or%20Leave%20the%20Exhibition%20After%20Onboarding.md); the steps of MOD-TAB-03, NAV-MNU-05 and ORG-VEW-04, rewritten when Readers got Modeling read-only, and the exhibition's promise of ACC-SGN-10 are in section 7 of the plan [2026-11-22 Read-only Modeling for Readers](../ui.admin/specs/2026-11-22%20Read-only%20Modeling%20for%20Readers.md); the cases of the business or private person at sign-up and of the agreements (ACC-SGN-14 to ACC-SGN-17) follow the plan [2026-12-01 Business or Private Person at Sign-up](../Storyteller/specs/2026-12-01%20Business%20or%20Private%20Person%20at%20Sign-up.md), their steps in Testiny only; the steps of ACC-MCH-04, SET-SEC-01, SET-SEC-05 and MON-AUD-03 were rewritten in Testiny for the plan [2026-12-26 Choose Which Machines Get Secrets](../Storyteller/specs/2026-12-26%20Choose%20Which%20Machines%20Get%20Secrets.md), which gave a project the choice which machines get its secrets. The cases of deleting and restoring organizations, projects and views (ORG-DEL-01 to ORG-DEL-07) are planned in section 20 of [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../Storyteller/specs/2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md); their steps are in Testiny and in the snapshot `src/Platform/UI.Admin.AutomationTests/src/Narration/case-steps.json`. The cases of letting an AI app write in a project (ACC-AIA-01 to ACC-AIA-07) are in the plan [2026-12-29 Test Cases of the AI Apps Page and Their Automation](specs/2026-12-29%20Test%20Cases%20of%20the%20AI%20Apps%20Page%20and%20Their%20Automation.md). How to run and write the tests: [automation-tests.md](automation-tests.md).

- **Reference**: `<section>-<sub-folder>-<n>`; it starts the Testiny precondition and the comment above the test.
- **Priority**: Elementary (the section's PR-gate test, `[Elementary]`), High, Medium or Low.
- **Role** (`[UserRole]`):
  - Any: any pool user.
  - Editor: Contributor or higher.
  - Admin: Administrator or Owner.
  - Secrets: ContributorWithSecrets or higher.
  - Owner.
  - Contributor and Reader: exactly that role, through `Target:RoleProjects`.
- **Mode**:
  - B: mock and deployed targets.
  - D: desktop only (`[DesktopOnly]`).
  - Ph: phone only (`[PhoneOnly]`).
  - M: mock only (`[MockOnly]`).
  - P: in a disposable project, or an organization of its own, that the test creates and, on a deployed target, deletes and purges when it ends (`[DisposableProject]`).
- **Test**: the method of the sub-folder's class, with the variant of its JSON model in parentheses. A method without one has no data; the reasons are in [Tests without an input model](#tests-without-an-input-model).

263 cases:

| Section | Folder | Cases |
|---|---|---|
| [Access](#access) | `Tests/Access` | 54 |
| [Organizations and Projects](#organizations-and-projects) | `Tests/Projects` | 19 |
| [Navigation](#navigation) | `Tests/Navigation` | 23 |
| [Annotations](#annotations) | `Tests/Annotations` | 34 |
| [Configurations](#configurations) | `Tests/Configurations` | 28 |
| [Modeling](#modeling) | `Tests/Modeling` | 28 |
| [Graph](#graph) | `Tests/Graph` | 18 |
| [Key-Values](#key-values) | `Tests/KeyValues` | 31 |
| [Settings](#settings) | `Tests/Settings` | 21 |
| [Monitoring](#monitoring) | `Tests/Monitoring` | 7 |

## Access

### Sign In and Account (`SignInTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ACC-SGN-01 | 1 | A signed-in user sees the organizations and the target project | Elementary | Any | B | `SignIn_ShowsOrganizations` |
| ACC-SGN-02 | 12 | Signing out shows the sign-in page, and Continue with AuthKit signs in again | High | Any | B | `SignIn_SignOutAndContinue_ReturnsToLastProject` |
| ACC-SGN-03 | 13 | A signed-out deep link signs in and returns to the requested page | High | Any | B | `SignIn_SignedOutDeepLink_ReturnsToThePage` |
| ACC-SGN-04 | 19 | The login, callback and unsupported pages handle the return path, sign-in errors and the configured state | Medium | Any | B | `SignIn_LoginPage_HandlesReturnPathAndErrors(foreign-return-paths)` |
| ACC-SGN-05 | 20 | The Account page shows the profile and the memberships, and a membership opens its project | Medium | Any | B | `Account_Memberships_OpenTheProject` |
| ACC-SGN-06 | 21 | A new user passes the onboarding steps and creates the first organization and project | Medium | Any | M | `Onboarding_NewUser_CreatesFirstOrganization(spaced-description)` |
| ACC-SGN-07 | 492 | The welcome and residency steps of onboarding introduce the platform, state the EU hosting and list the sub-processors | Medium | Any | M | `Onboarding_WelcomeAndResidency_StateEuHostingAndSubProcessors` |
| ACC-SGN-08 | 493 | The security step of onboarding explains secrets, machines, people and security testing and links to the details | Low | Any | M | `Onboarding_Security_ExplainsSafeguardsAndLinksToDetails` |
| ACC-SGN-09 | 494 | Back, Next, the step list and the browser's back move between the onboarding steps and keep what was entered | Medium | Any | M | `Onboarding_Steps_MoveBackAndForthAndKeepInput(organization-name-only)` |
| ACC-SGN-10 | 495 | A new user joins the exhibition with an own organization and opens it as a Reader | High | Any | M | `Onboarding_JoinExhibitionWithOrganization_OpensItAsReader(business-northwind-subject)` |
| ACC-SGN-11 | 496 | A new user joins only the exhibition and creates an organization later | Medium | Any | M | `Onboarding_JoinOnlyExhibition_CreatesOrganizationLater(business)` |
| ACC-SGN-12 | 497 | Onboarding has no exhibition step when the deployment has none | Medium | Any | M | `Onboarding_NoExhibition_HasFourSteps` |
| ACC-SGN-13 | 498 | Sign out on onboarding returns to the sign-in page | Low | Any | M | `Onboarding_SignOut_ReturnsToSignIn` |
| ACC-SGN-14 | 515 | An account is asked once to accept new versions of the agreements, and the Account page lists every acceptance | Medium | Any | M | `Agreements_NewVersions_AskedOnceAndListed(both-versions-raised)` |
| ACC-SGN-15 | 516 | The wizard ends only with the answer to how the person signs up and the age confirmed | Medium | Any | M | `Onboarding_WithoutSignUpAnswers_EndsNothing(business)` |
| ACC-SGN-16 | 517 | A new user signs up as a private person, with the Customer License Agreement and the Privacy Policy and without the Data Processing Agreement | Medium | Any | M | `Onboarding_PrivatePerson_AcceptsLicenseWithoutDataProcessing(private-person)` |
| ACC-SGN-17 | 518 | A private person switches to business on the Account page, and a business account can't switch back | Medium | Any | M | `Account_PrivatePerson_SwitchesToBusiness(private-person)` |

The cases of the onboarding wizard (ACC-SGN-06 to ACC-SGN-13, and ACC-SGN-15 and ACC-SGN-16 of its question how the person signs up) are in the class's second file, `SignInTests.Onboarding.cs`; the cases of the agreements (ACC-SGN-14, the question of new versions, and ACC-SGN-17, the switch of a private person to business on the Account page) in its third, `SignInTests.Agreements.cs`.

### Members (`MemberTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ACC-MEM-01 | 50 | The project Members page lists the members, locks the own role and highlights a member | High | Admin | B | `Members_ProjectPage_LocksOwnRoleAndHighlights` |
| ACC-MEM-02 | 52 | The only Owner of a new project can be neither demoted nor removed | Medium | Owner | B,P | `Members_OnlyOwner_CannotBeDemotedOrRemoved(new-project)` |
| ACC-MEM-03 | 54 | An Owner changes the role of a member and removes another member | Medium | Owner | M | `Members_ChangeRoleAndRemove_UpdatesTable(one-promoted-one-removed)` |
| ACC-MEM-04 | 55 | Below Administrator the Members page offers no Invite and no access | Medium | Contributor | B | `Members_Contributor_ShowsNoAccess` |
| ACC-MEM-05 | 512 | A Contributor leaves a project from its Settings and loses access to it | High | Contributor | M | `Members_ContributorLeavesProject_LosesAccess` |
| ACC-MEM-06 | 513 | A visitor leaves the exhibition from its Settings, and the Organizations page offers it again | Medium | Any | M | `Members_VisitorLeavesExhibition_OffersItAgain` |
| ACC-MEM-07 | 514 | The only Owner of a project cannot leave it | Medium | Owner | B,P | `Members_OnlyOwner_CannotLeave(new-project)` |

### Invitations (`InvitationTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ACC-INV-01 | 77 | Invite one person, resend and copy the link, then revoke the invitation | High | Admin | B | `Invitations_InviteResendRevoke_EndsRevoked(one-address)` |
| ACC-INV-02 | 79 | Several typed addresses get one invitation each, with one role and expiry | Medium | Owner | B | `Invitations_TypedList_SendsOneRoleAndExpiry(three-contributors-for-14-days)` |
| ACC-INV-03 | 80 | A list pasted from a mail client invites people to the organization | Medium | Owner | B | `Invitations_PastedListToOrganization_SendsEach(display-names-and-a-repeat)` |
| ACC-INV-04 | 82 | Missing, invalid and already invited addresses are refused | High | Admin | B | `Invitations_InvalidAndPendingAddresses_AreRefused(one-invalid-one-pending)` |

### My Invitations (`MyInvitationTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ACC-MYI-01 | 104 | A self-invitation is declined on Invitations, and a second one is accepted | Medium | Admin | B | `MyInvitations_SelfInvitation_DeclineThenAccept(made-up-landing-id)` |
| ACC-MYI-02 | 106 | An invited user without an account joins through Invitations | Medium | Any | M | `MyInvitations_InvitedNewUser_JoinsProject` |
| ACC-MYI-03 | 107 | The invitation landing asks a signed-out visitor to continue to the sign-in | Low | Any | B | `MyInvitations_LandingSignedOut_ContinuesToSignIn(made-up-invitation)` |

### Machines (`MachineTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ACC-MCH-01 | 132 | Create an API key machine, store its one-time credentials and delete it | High | Editor | B | `Machines_CreateApiKey_ShowsCredentialsOnce(api-key)` |
| ACC-MCH-02 | 135 | Reset replaces the API key, and Delete needs the exact id | High | Editor | B | `Machines_ResetApiKey_ShowsNewKey(api-key)` |
| ACC-MCH-03 | 139 | Presets and scope rules of New machine | Medium | Admin | B | `Machines_Presets_ReplaceScopes` |
| ACC-MCH-04 | 141 | A machine with management and secrets scopes, and its detail panel | Medium | Admin | B | `Machines_ManagementAndSecretsScopes_ShowOnDetail(backup-with-secrets-write)` |
| ACC-MCH-05 | 160 | A Contributor gives neither management nor secrets scopes | High | Contributor | B | `Machines_Contributor_GivesRuntimeScopesOnly(ci-writer)` |
| ACC-MCH-06 | 161 | A Contributor can neither reset nor delete machines with elevated scopes | Medium | Contributor | M | `Machines_Contributor_CannotResetElevatedMachines(one-runtime-three-elevated)` |
| ACC-MCH-07 | 162 | A machine restricted to an annotation | Medium | Owner | B,P | `Machines_AnnotationRestriction_ShowsKey(one-responsibility)` |
| ACC-MCH-08 | 163 | A Reader has no access to Machines | Low | Reader | B | `Machines_Reader_ShowsNoAccess` |

### Machine Certificates (`MachineCertificateTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ACC-CRT-01 | 182 | A Certificate machine shows its certificate once and downloads it | Medium | Owner | B,P | `Certificates_CertificateMachine_DownloadsPfx(certificate)` |
| ACC-CRT-02 | 183 | A CertificateAndApiKey machine uses a shared certificate, and its reset issues only a new API key | Medium | Owner | B,P | `Certificates_SharedCertificateMachine_ResetsApiKeyOnly(certificate-and-api-key)` |
| ACC-CRT-03 | 184 | Issue a shared certificate, download it and revoke it with its thumbprint prefix | High | Owner | B,P | `Certificates_IssueSharedCertificate_DownloadsAndRevokes(thirty-days)` |

### Federation (`FederationTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ACC-FED-01 | 204 | Add, edit and delete a trusted issuer from the GitHub template | High | Owner | B,P | `TrustedIssuers_AddEditDelete_UpdatesList(github-one-owner)` |
| ACC-FED-02 | 206 | Issuer templates fill the dialog, and invalid or taken names and an http issuer are refused | Medium | Owner | B,P | `TrustedIssuers_TemplatesAndValidation_GuideInput(invalid-taken-and-http)` |
| ACC-FED-03 | 209 | From no trusted issuer to a Federated machine with its setup | High | Owner | B,P | `Federation_NoIssuerToFederatedMachine_ShowsSetup(github-production-subject)` |
| ACC-FED-04 | 216 | Federation rules are set up and edited on the machine detail | Medium | Owner | B,P | `Federation_EditRules_SavesAndValidates(staging-subject-and-foreign-audience)` |
| ACC-FED-05 | 217 | The JWKS URI and Pasted JWKS key sources need their keys, and the Key source column shows them | Low | Owner | B,P | `TrustedIssuers_KeySources_RequireJwks(http-uri-pasted-keys-https-uri)` |

### AI Apps (`AiAppTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ACC-AIA-01 | 586 | A person lets an AI app write in a project for the time they choose | High | Any | M | `AiApps_LinkOfAnApp_AllowedForTheChosenTime(eight-hours)` |
| ACC-AIA-02 | 587 | Revoke ends the write access of an AI app, and the audit of the organization keeps both | High | Any | M | `AiApps_Revoke_EndsTheAccessAndIsAudited` |
| ACC-AIA-03 | 588 | A code can be typed, a wrong one is refused with the reason, and Don't allow sends nothing | Medium | Any | M | `AiApps_TypedCode_IsCheckedAndCanBeRefused(letters-short-unknown-and-spaced)` |
| ACC-AIA-04 | 589 | Letting an app write needs a recent sign-in, and the chosen time survives it | Medium | Any | M | `AiApps_StaleSignIn_IsConfirmedFirst(seven-days)` |
| ACC-AIA-05 | 590 | A signed-out person opens an app's link and comes back to the request after the sign-in | Medium | Any | M | `AiApps_SignedOutLink_ReturnsToTheRequest` |
| ACC-AIA-06 | 591 | A person who may not write in the project can't let an app write there | Medium | Any | M | `AiApps_RoleTooLow_CannotAllow` |
| ACC-AIA-07 | 592 | No app is let to write in a deleted project, and the page says why | Medium | Any | M | `AiApps_DeletedProject_IsRefusedWithTheReason` |

Mock only: a request comes from an app that is connected through the MCP server, and in the mock one waits for `acme.billing` under the code `482-915-037`.

## Organizations and Projects

### Organizations (`OrganizationTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ORG-ORG-01 | 8 | New organization creates the organization with its first project and lists it | High | Any | B | `Organization_Create_ListsItWithFirstProject(organization-with-described-project)` |
| ORG-ORG-02 | 23 | New organization validates the names and rejects an existing project | Medium | Owner | B | `Organization_CreateInvalid_ShowsFieldErrors(malformed-reserved-and-long)` |
| ORG-ORG-03 | 510 | A user with an account joins the exhibition from the Organizations page and opens it as a Reader | High | Any | M | `Organization_JoinExhibition_OpensItAsReader` |
| ORG-ORG-04 | 511 | The Organizations page offers the exhibition only to a user who is not its member, on a deployment that has one | Medium | Any | M | `Organization_ExhibitionOffer_HiddenForMemberOrWithoutExhibition(exhibition-of-the-mock)` |

### Projects (`ProjectTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ORG-PRJ-01 | 5 | New project opens its annotations and its Settings show the description | Elementary | Owner | B | `Project_Create_OpensSettings(described-project)` |
| ORG-PRJ-02 | 26 | New project validates the name and rejects an existing project | Medium | Owner | B | `Project_CreateInvalid_ShowsFieldErrors(malformed-reserved-and-long)` |
| ORG-PRJ-03 | 28 | A project member without an organization role cannot create projects | Medium | Reader | M | `Project_CreateWithoutOrganizationRole_IsDisabled` |

### Views (`ProjectViewTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ORG-VEW-01 | 31 | New view creates a view that Compare links to and the list opens | High | Owner | B,P | `Views_Create_LinksCompareAndOpensView(described-view)` |
| ORG-VEW-02 | 34 | Register the discovered default view and edit its description | Medium | Owner | B,P | `Views_RegisterDefault_EditsDescription(described-default-view)` |
| ORG-VEW-03 | 36 | New view validates the name and rejects an existing view | Medium | Admin | B | `Views_CreateInvalid_ShowsNameErrors(malformed-reserved-and-existing)` |
| ORG-VEW-04 | 37 | A Reader lists the views and compares them, without managing actions | Medium | Reader | B | `Views_Reader_ListsWithoutManagingActions` |
| ORG-VEW-05 | 38 | A Contributor compares views but cannot create, register or edit them | Low | Contributor | B | `Views_Contributor_ComparesWithoutManaging` |

### Delete and Restore (`DeletionTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ORG-DEL-01 | 535 | An Owner deletes a project from its Danger zone, and Undo of the toast restores it | High | Owner | B,P | `Deletion_ProjectFromDangerZone_UndoRestoresIt(empty-project)` |
| ORG-DEL-02 | 536 | A deleted project is listed in the organization's Recently deleted and restored from there | High | Owner | B,P | `Deletion_ProjectRestoredFromRecentlyDeleted_ReopensIt(empty-project)` |
| ORG-DEL-03 | 537 | Delete now purges a deleted project, whose deep link then shows it purged | Medium | Owner | B,P | `Deletion_DeleteNow_PurgesTheProject(empty-project)` |
| ORG-DEL-04 | 538 | An Owner deletes an organization with its projects, its deep link shows the deletion, and Organizations restores it | High | Any | B,P | `Deletion_Organization_RestoredOnOrganizations(organization-with-one-project)` |
| ORG-DEL-05 | 539 | Delete a view on Views, see its deep link, and restore it with Show deleted | High | Owner | B,P | `Deletion_View_ShowDeletedRestoresIt(empty-view)` |
| ORG-DEL-06 | 540 | A deep link into a deleted project shows the deletion, and Restore opens the page again | Medium | Owner | B,P | `Deletion_DeepLinkToDeletedProject_RestoreReopensIt(empty-project)` |
| ORG-DEL-07 | 541 | Below Owner a member gets no Danger zone and no organization settings | Medium | Reader | B | `Deletion_BelowOwner_NoDangerZoneOrOrganizationSettings` |

A delete, a restore and a purge need a sign-in within the API's step-up window, so on a deployed target each of these tests signs in afresh first (`SignInRecentlyAsync`). ORG-DEL-04 deletes an organization of its own (`CreateDisposableOrganizationAsync`; New organization is for any user), the others a disposable project. ORG-DEL-03 waits on a deployed target until the API's worker purged the project (at most six minutes). ORG-DEL-07 stands for every role below Owner with a Reader: the mock has no user who is exactly an Administrator, and the pool's Admin may be an Owner.

## Navigation

### Navigation Menu (`NavigationMenuTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| NAV-MNU-01 | 6 | Navigation menu opens the pages of the view, the project and the app | Elementary | Any | B | `Navigation_MobileMenu_OpensPages` |
| NAV-MNU-02 | 22 | Pages outside the view keep the sections of the last view | High | Any | B | `Navigation_OtherPages_KeepLastViewSections(unregistered-view)` |
| NAV-MNU-03 | 24 | An Administrator's menu lists every entry without locks | High | Admin | B | `Navigation_AdministratorMenu_ListsEveryEntryUnlocked(administrator-tab)` |
| NAV-MNU-04 | 27 | A Contributor's menu leaves out Members, Monitor and Export & Import | Medium | Contributor | B | `Navigation_ContributorMenu_HidesAdministration(two-tabs)` |
| NAV-MNU-05 | 30 | A Reader's menu locks the editing sections | Medium | Reader | B | `Navigation_ReaderMenu_LocksEditingSections(page-and-two-tabs)` |
| NAV-MNU-06 | 33 | Unpinning the sidebar moves the menu behind Open navigation and is kept | Medium | Any | B,D | `Sidebar_Unpin_MovesMenuBehindButtonAndIsKept` |
| NAV-MNU-07 | 35 | The icon rail expands and collapses, and [ toggles the docked sidebar | Low | Any | B,D | `Sidebar_IconRail_ExpandsCollapsesAndToggles` |

### Context Switcher (`NavigationContextSwitcherTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| NAV-CTX-01 | 66 | The view switcher changes the view, keeps the section and marks the default view | High | Any | B,D | `ContextSwitcher_PickView_KeepsSection(unregistered-view)` |
| NAV-CTX-02 | 68 | The project switcher keeps the project section and the view section | High | Owner | B,P | `ContextSwitcher_PickProject_KeepsSection(one-new-project)` |
| NAV-CTX-03 | 70 | The organization switcher lists the organizations and opens an overview | Medium | Any | B | `ContextSwitcher_PickOrganization_OpensOverview` |

### Command Palette (`NavigationCommandPaletteTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| NAV-PAL-01 | 72 | The command palette opens pages and projects, also from a text box | High | Any | B | `CommandPalette_PagesAndProjects_Navigate(page-and-unmatched-filter)` |
| NAV-PAL-02 | 75 | The palette's editor actions create an annotation that the palette then finds and lists as recent | Medium | Editor | B | `CommandPalette_EditorActions_FindAndRecallAnnotation(one-responsibility)` |
| NAV-PAL-03 | 76 | The theme switches in the palette and on the Account page and is kept | Medium | Any | B | `Theme_SwitchInPaletteAndAccount_IsKept` |

### Keyboard Shortcuts (`NavigationShortcutTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| NAV-KEY-01 | 115 | The keyboard shortcuts help opens from ?, the user menu and the palette | Medium | Any | B | `Shortcuts_Help_OpensFromKeyUserMenuAndPalette` |
| NAV-KEY-02 | 116 | Go-to shortcuts open the sections of the last view and are ignored in text boxes | Medium | Any | B | `Shortcuts_GoTo_OpenSectionsOfLastView(chain-typed-as-text)` |

### Routing (`NavigationRoutingTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| NAV-RTE-01 | 117 | An unknown address shows Page not found, and Go home opens the last view | Medium | Any | B | `Routing_UnknownAddress_ShowsPageNotFound(unknown-section)` |
| NAV-RTE-02 | 119 | An organization or a project outside the memberships shows No access | High | Any | B | `Routing_ForeignContext_ShowsNoAccess(unknown-organization-and-project)` |
| NAV-RTE-03 | 120 | Home, the project address and the app root open the last context | Medium | Any | B | `Routing_Home_OpensLastContext` |
| NAV-RTE-04 | 121 | Each section of a view comes back with its own filter until a reload | Medium | Any | B | `PageMemory_ReturnToSection_RestoresItsFilter(two-filters-without-matches)` |
| NAV-RTE-05 | 122 | Old project links open their new sections | Low | Admin | B | `Routing_OldProjectLinks_OpenTheirSections` |

### Detail Panel (`NavigationDetailPanelTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| NAV-DET-01 | 142 | The detail pins, resizes by keyboard and keeps its mode for every detail | Medium | Editor | B,D | `DetailPanel_PinAndResize_KeptForEveryDetail(one-responsibility)` |
| NAV-DET-02 | 143 | The detail goes full screen and stays so after a reload | Medium | Editor | B,D | `DetailPanel_FullScreen_SurvivesReload(one-responsibility)` |
| NAV-DET-03 | 144 | On a phone the detail covers the list until Back to the list | Medium | Editor | B,Ph | `DetailPanel_Phone_CoversListUntilBack(one-responsibility)` |

## Annotations

### Bulk Create (`AnnotationBulkCreateTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ANN-BLK-01 | 2 | Bulk create a responsibility and find it in the grid | Elementary | Editor | B | `Annotations_CreateResponsibility_AppearsInGrid(new-responsibility)` |
| ANN-BLK-02 | 18 | Compact lines create their missing ancestors | High | Editor | B | `BulkCreate_CompactLines_CreatesMissingAncestors(execution-and-compact-usage)` |
| ANN-BLK-03 | 64 | Review marks existing, duplicate and invalid lines and enforces the limit | High | Editor | B | `BulkCreate_ReviewProblems_BlockUntilRemoved(five-invalid-lines)` |
| ANN-BLK-04 | 67 | Bulk create over a deleted key offers Restore | Medium | Editor | B | `BulkCreate_DeletedKey_OffersRestore(deleted-subject)` |

### New Annotation (`AnnotationCreateTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ANN-NEW-01 | 69 | New annotation creates an execution with its missing ancestors | High | Editor | B | `NewAnnotation_Execution_CreatesMissingAncestors(titled-execution)` |
| ANN-NEW-02 | 71 | New annotation rejects dotted names and existing keys | Medium | Editor | B | `NewAnnotation_InvalidOrExistingKey_DisablesCreate(dotted-existing-and-new-name)` |
| ANN-NEW-04 | 73 | New annotation over a deleted key: Cancel, Restore and update, Create new | Medium | Editor | B | `NewAnnotation_DeletedKey_RestoresOrRecreates(two-deleted-subjects)` |

### Filtering (`AnnotationFilterTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ANN-FLT-01 | 110 | Filter qualifiers, negation, OR, chips and count | High | Editor | B | `AnnotationFilter_Qualifiers_NarrowTheCatalog(two-executions-of-one-subject)` |
| ANN-FLT-02 | 111 | Invalid filter terms warn and are ignored; the syntax examples fill the box | Low | Any | B | `AnnotationFilter_InvalidTerms_WarnAndAreIgnored(unknown-and-empty-terms)` |
| ANN-FLT-03 | 112 | Filters bottom sheet on a phone | Medium | Any | B,Ph | `AnnotationFilter_PhoneSheet_BuildsTheQuery(type-status-and-configuration)` |

### Catalog (`AnnotationCatalogTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ANN-CAT-01 | 113 | Tree shows every path by subject and by responsibility | High | Editor | B,D | `AnnotationTree_Perspectives_ShowEveryPath(one-unit-of-execution)` |
| ANN-CAT-02 | 114 | Bulk bar disables, enables, adds and removes a label, and deletes selected rows with Undo | High | Editor | B,D | `AnnotationBulkBar_SelectedRows_ChangeDeleteAndUndo(three-subjects-one-label)` |
| ANN-CAT-03 | 145 | An empty view shows the empty state with create actions | Medium | Editor | B | `AnnotationCatalog_EmptyView_OffersCreateActions(unregistered-view)` |
| ANN-CAT-04 | 146 | Reload the catalog shows an annotation created elsewhere | Low | Editor | B | `AnnotationCatalog_Reload_ShowsAnnotationsCreatedElsewhere(one-subject)` |
| ANN-CAT-05 | 148 | Returning from another section restores the filter, detail, tab, selection and sorting | Medium | Editor | B | `AnnotationCatalog_ReturnFromSection_RestoresPageMemory(two-subjects)` |

### Detail (`AnnotationDetailTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ANN-DET-01 | 152 | Open an annotation from the list and close it back to the filtered list | High | Editor | B | `AnnotationDetail_OpenFromList_ClosesBackToTheFilter(one-subject)` |
| ANN-DET-02 | 154 | Keyboard: J and K move, Enter opens, Escape closes, / focuses the filter | Medium | Editor | B,D | `AnnotationDetail_Keyboard_MovesOpensAndCloses(three-subjects)` |
| ANN-DET-03 | 176 | More actions copy the link and the key, and the header links lead to the graph and the configuration | Medium | Editor | B | `AnnotationDetail_MoreActions_CopyAndShowInGraph(one-subject)` |
| ANN-DET-04 | 177 | Breadcrumb, Lineage and Relations lead through ancestors and descendants | Medium | Editor | B | `AnnotationDetail_Lineage_LinksAncestorsAndDescendants(six-executions)` |
| ANN-DET-05 | 178 | History lists the creation, the update and the ancestor cause | Medium | Editor | B | `AnnotationHistory_CreateAndUpdate_ListsEntries(titled-execution)` |
| ANN-DET-06 | 180 | Old annotation tab URLs open the configuration tabs | Low | Any | B | `AnnotationDetail_OldTabUrls_Redirect(never-created-subject)` |

### Annotation Form (`AnnotationFormTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ANN-FRM-01 | 181 | Title and Markdown description save, and the preview is safe | High | Editor | B | `AnnotationForm_TitleAndMarkdown_SaveAndPreviewSafely(markdown-with-html-and-links)` |
| ANN-FRM-02 | 198 | Field limits show their messages and block Save | Medium | Editor | B | `AnnotationForm_FieldLimits_BlockSave(one-character-over-each-limit)` |
| ANN-FRM-03 | 200 | Disabled switch and validity dates drive the status | Medium | Editor | B | `AnnotationForm_DisabledAndDates_DriveStatus(starts-in-ten-days-expired-yesterday)` |
| ANN-FRM-04 | 202 | JSON and YAML modes edit the annotation and guard the key fields | Medium | Editor | B | `AnnotationForm_JsonAndYaml_EditAndGuardKeyFields(title-and-changed-key)` |
| ANN-FRM-05 | 205 | Labels: create one, reuse it on a second annotation and filter by it | Medium | Editor | B | `AnnotationForm_Labels_CreateReuseAndFilter(two-subjects-one-label)` |
| ANN-FRM-06 | 207 | Values editor: typed rows, duplicate keys and Edit all as JSON | Medium | Editor | B | `AnnotationForm_Values_TypedRowsAndDuplicates(text-and-number)` |
| ANN-FRM-07 | 218 | Unit fields: unit type, definition and the Cron hint | Medium | Editor | B | `AnnotationForm_UnitFields_TypeDefinitionAndCronHint(nightly-cron-expression)` |
| ANN-FRM-08 | 219 | Unsaved changes: Revert, Keep editing and Discard | High | Editor | B | `AnnotationForm_UnsavedChanges_RevertKeepOrDiscard(two-subjects-one-title)` |

### Delete and Restore (`AnnotationDeleteTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ANN-DEL-01 | 220 | Delete from the detail with descendants, then Undo | High | Editor | B | `AnnotationDelete_WithDescendants_UndoRestores(responsibility-with-two-descendants)` |
| ANN-DEL-02 | 222 | A deleted key's detail shows the banner and restores with or without descendants | Medium | Editor | B | `AnnotationDelete_DeletedDetail_RestoresFromBanner(subject-with-one-context)` |

### Role Access (`AnnotationRoleTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| ANN-ROL-01 | 223 | A Reader gets no create actions, not even in an empty view | High | Reader | B | `AnnotationAccess_Reader_HasNoCreateActions(unregistered-view)` |
| ANN-ROL-02 | 225 | Exactly a Contributor can create, edit and delete | Medium | Contributor | B | `AnnotationAccess_Contributor_CreatesEditsDeletes(titled-subject)` |
| ANN-ROL-03 | 226 | A Reader sees an existing annotation read-only, without a bulk bar | Medium | Reader | M | `AnnotationAccess_Reader_SeesDetailReadOnly` |

## Configurations

### Create and Delete (`ConfigurationCreateTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| CFG-CRE-01 | 3 | Create empty, save a JSON document, and the Effective tab shows it | Elementary | Editor | B | `Configurations_SetDocument_EffectiveShowsIt(text-number-and-flag)` |
| CFG-CRE-02 | 63 | New configuration offers only annotations without their own configuration | High | Editor | B | `Configurations_NewDialog_OffersOnlyKeysWithoutConfiguration(new-responsibility)` |
| CFG-CRE-03 | 74 | Start from template copies the type template, and Create empty still inherits it | High | Owner | B,P | `Configurations_StartFromTemplate_CopiesTypeTemplate(four-defaults)` |
| CFG-CRE-04 | 81 | Delete own needs the typed key and returns to the empty state | High | Editor | B | `Configurations_DeleteOwn_NeedsTypedKey(wrong-text-then-key)` |

### Edit and Versions (`ConfigurationEditTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| CFG-EDT-01 | 83 | Unsaved changes ask before leaving, and Revert drops them | High | Editor | B | `Configurations_UnsavedChanges_AskBeforeLeaving(count-changed-extra-added)` |
| CFG-EDT-02 | 95 | A syntax error disables Save and blocks the format switch | Medium | Editor | B | `Configurations_SyntaxError_BlocksSaveAndFormatSwitch(missing-value-then-big-number)` |
| CFG-EDT-03 | 109 | YAML mode edits and saves the document, and the format stays in the URL | Medium | Editor | B | `Configurations_YamlMode_SavesAndKeepsFormat(count-changed-label-added)` |
| CFG-EDT-04 | 123 | Versions lists every save and compares two versions | High | Editor | B | `Configurations_Versions_CompareShowsDiff(one-line-changed)` |

### Save Conflicts (`ConfigurationConflictTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| CFG-CON-01 | 125 | A concurrent change of the same value opens the conflict dialog, and Overwrite saves mine | High | Editor | B | `Configurations_ConcurrentChange_OverwriteSavesMine(same-value-changed)` |
| CFG-CON-02 | 140 | Reload, discard mine takes the stored version, and Copy mine copies mine | Medium | Editor | B | `Configurations_ConcurrentChange_ReloadTakesTheirs(same-value-changed)` |
| CFG-CON-03 | 150 | A concurrent change of another value merges without a conflict | Low | Editor | B | `Configurations_ConcurrentChangeElsewhere_MergesWithoutConflict(another-value-added)` |

### Schema and Form (`ConfigurationSchemaFormTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| CFG-SCH-01 | 159 | The form follows the annotation's schema, and the Schema tab lists it | High | Editor | B | `Configurations_SchemaForm_SavesValue(required-number-and-flag)` |
| CFG-SCH-02 | 169 | A schema violation lists the errors, and Save anyway stores the document | High | Editor | B | `Configurations_SchemaViolation_SaveAnywayStoresIt(value-over-the-maximum)` |
| CFG-SCH-03 | 174 | An inherited value shows as a placeholder, with Override and Reset to inherited | Medium | Editor | B | `Configurations_InheritedValue_OverrideAndReset(one-inherited-number)` |
| CFG-SCH-04 | 185 | Lists and maps of the form add nested values | Medium | Editor | B | `Configurations_FormListsAndMaps_SaveNestedValues(one-tier-and-one-header)` |

### Inheritance (`ConfigurationInheritanceTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| CFG-INH-01 | 187 | A child's Effective merges the parent's configuration and keeps it after Delete own | High | Editor | B | `Configurations_Effective_MergesParentConfiguration(limit-overridden)` |
| CFG-INH-02 | 192 | Composition shows the step that set each line and links the parent | Medium | Editor | B | `Configurations_Composition_ShowsStepOfEachLine(limit-overridden)` |
| CFG-INH-03 | 210 | The breadcrumb and Lineage open the parent's configuration, and Annotation opens the annotation | Medium | Editor | B | `Configurations_BreadcrumbAndLineage_OpenParent(unit-of-a-responsibility)` |

### Bindings and Resolved (`ConfigurationBindingTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| CFG-BND-01 | 214 | Resolved is hidden until Reveal and shows the evaluated bindings | High | Editor | B | `Configurations_Resolved_RevealShowsEvaluatedBindings(url-bound-to-its-base)` |
| CFG-BND-02 | 221 | A binding that cannot be evaluated shows the binding error | Medium | Editor | B | `Configurations_Resolved_ShowsBindingError(missing-path)` |
| CFG-BND-03 | 224 | The JSON editor completes @config paths, explains them on hover, and Bindings filters the reference | Medium | Editor | B | `Configurations_JsonEditor_CompletesAndExplainsBindings(endpoint-bound-to-count)` |
| CFG-BND-04 | 227 | fx turns a form field into a binding, Use fills it, and Convert to value turns it back | Medium | Editor | B | `Configurations_FormBinding_UseAndConvertToValue(one-text-field)` |

### List and Navigation (`ConfigurationNavigationTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| CFG-NAV-01 | 228 | A saved configuration is listed with its version and author, and its row opens the detail | High | Editor | B | `Configurations_List_ShowsVersionAndOpensDetail(key-filter)` |
| CFG-NAV-02 | 229 | The tabs keep the filter, and Close returns to the list | Low | Editor | B | `Configurations_Tabs_KeepFilterAndCloseToList(run-filter)` |
| CFG-NAV-03 | 230 | Returning to Configurations reopens the last configuration and tab | Medium | Editor | B,D | `Configurations_Section_ReopensLastConfiguration(key-filter)` |

### Roles (`ConfigurationRoleTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| CFG-ROL-01 | 231 | A Contributor creates and saves a configuration, and Resolved leaves secret values out | Medium | Contributor | B | `Configurations_Contributor_EditsWithoutSecrets(text-number-and-flag)` |
| CFG-ROL-02 | 232 | A Reader gets no New and no create actions | Medium | Reader | B | `Configurations_Reader_HasNoCreateActions(key-that-does-not-exist)` |
| CFG-ROL-03 | 233 | A Reader sees an existing configuration read-only | Medium | Reader | M | `Configurations_Reader_SeesConfigurationReadOnly` |

## Modeling

### Tabs and Access (`ModelingTabsTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| MOD-TAB-01 | 14 | Modeling opens on Schemas and every tab opens its own page | High | Admin | B | `Modeling_OpenTabs_EachTabOpensItsPage` |
| MOD-TAB-02 | 40 | Old URLs of the merged pages redirect to their Modeling tabs | Low | Editor | B | `Modeling_OldUrls_RedirectToModelingTabs(unknown-type)` |
| MOD-TAB-03 | 42 | A Reader browses Modeling read-only, with the Administrators only lock on Export & Import | High | Reader | B | `Modeling_Reader_BrowsesReadOnly` |
| MOD-TAB-04 | 43 | A Contributor gets four tabs, the Administrators only lock and no Delete permanently | High | Contributor | B | `Modeling_Contributor_GetsNoAdministratorFeatures(new-subject)` |
| MOD-TAB-05 | 44 | Modeling returns to the last tab, detail and query after another section | Medium | Editor | B | `Modeling_ReturnFromOtherSection_RestoresLastTab` |
| MOD-TAB-06 | 46 | A dirty schema editor asks Discard changes? before another tab opens | Medium | Editor | B,D | `Modeling_LeaveDirtySchemaEditor_AsksToDiscard(string-changed-to-number)` |

### Schemas (`ModelingSchemaTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| MOD-SCH-01 | 92 | Create an annotation schema for a new annotation | Elementary | Editor | B | `Schemas_CreateAnnotationSchema_ListsVersionOne(one-titled-property)` |
| MOD-SCH-02 | 93 | New schema offers the kinds and only the types that can descend, then opens the editor | High | Editor | B | `Schemas_NewSchemaDialog_OpensDescendantTypeEditor(execution-below-a-responsibility)` |
| MOD-SCH-03 | 96 | Create and delete a type schema | High | Owner | B,P | `Schemas_CreateAndDeleteTypeSchema_UpdatesTypeRow(responsibility-with-a-flag)` |
| MOD-SCH-04 | 99 | Meta-schema and syntax errors block saving a schema, and Revert restores it | High | Editor | B | `Schemas_InvalidDocument_BlocksSaveUntilFixed(unknown-type-then-syntax-error)` |
| MOD-SCH-05 | 101 | A schema that breaks a configuration lists it, and Save anyway forces it | High | Editor | B | `Schemas_BreakingChange_SaveAnywayForcesIt(retries-over-the-maximum)` |
| MOD-SCH-06 | 103 | The form preview renders the schema and keeps sample data | Medium | Editor | B | `Schemas_FormPreview_RendersObjectSchema(titled-property-then-array)` |
| MOD-SCH-07 | 105 | Schema versions show the history and a comparison, and a typed delete keeps them restorable | Medium | Editor | B | `Schemas_VersionsAndDelete_KeepHistoryToRestore(maximum-raised)` |

### Templates (`ModelingTemplateTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| MOD-TPL-01 | 147 | Create, edit, version and delete a template | High | Owner | B,P | `Templates_CreateEditAndDelete_KeepsVersions(retries-raised)` |
| MOD-TPL-02 | 149 | A concurrent template change opens the conflict dialog | Medium | Owner | B,P | `Templates_ConcurrentChange_OpensConflictDialog(retries-changed-by-two-writers)` |

### Export and Import (`ModelingExportImportTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| MOD-EXI-01 | 151 | Export the view as a folder of JSON files and check it back in | High | Admin | B | `Export_FolderOfJsonFiles_ChecksBackInUnchanged(new-responsibility)` |
| MOD-EXI-02 | 153 | Export only some kinds, require one kind, and export a Git repository | Medium | Admin | B | `Export_KindsAndGitFormat_ShapeTheArchive(annotations-and-templates-then-git)` |
| MOD-EXI-03 | 155 | Check an archive with a new annotation, then Import now | High | Admin | B | `Import_CheckThenImportNow_CreatesAnnotation(new-responsibility-and-notes)` |
| MOD-EXI-04 | 156 | Skip keeps an existing document, and the result shows again after a reload | Medium | Admin | B | `Import_SkipExisting_KeepsItAfterReload(one-existing-one-new)` |
| MOD-EXI-05 | 171 | A file that is not a zip is refused, and excluded, ignored and invalid files are reported | Medium | Admin | B | `Import_FaultyArchive_ReportsEveryProblem(valid-invalid-excluded-and-ignored)` |
| MOD-EXI-06 | 172 | A schema that breaks a configuration fails the import unless forced | Medium | Admin | B | `Import_BreakingSchema_FailsUnlessForced(retries-over-the-maximum)` |
| MOD-EXI-07 | 173 | The toaster reports an import that ended after leaving the page | Low | Admin | B | `Import_EndedElsewhere_ToastShowsResult(new-responsibility)` |
| MOD-EXI-08 | 175 | Overwrite, the default, updates an existing document | High | Admin | B | `Import_OverwriteExisting_UpdatesDocument(second-title-for-one-key)` |

### Deleted (`ModelingDeletedTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| MOD-DEL-01 | 196 | Deleted lists the root of a deletion and Show cascaded adds its descendants | High | Editor | B | `Deleted_ShowCascaded_ListsDescendants(subject-with-context)` |
| MOD-DEL-02 | 199 | Restore a deletion with and without its descendants | High | Editor | B | `Deleted_Restore_WithAndWithoutDescendants(two-subjects-with-contexts)` |
| MOD-DEL-03 | 201 | Bulk restore of selected deletions | Low | Editor | B | `Deleted_BulkRestore_RestoresSelection(two-subjects)` |
| MOD-DEL-04 | 203 | Delete permanently needs the typed key, or the typed count for several | Medium | Admin | B | `Deleted_DeletePermanently_NeedsTypedConfirmation(one-with-context-two-without)` |

### Compare Views (`ModelingCompareTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| MOD-CMP-01 | 208 | Compare views is disabled without another view, then preselects it and shows the difference | Medium | Owner | B,P | `CompareViews_OtherView_PreselectedAndDiffed(one-value-differs)` |

## Graph

### Overview (`GraphOverviewTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| GRA-OVR-01 | 16 | Graph focused on a created tree shows its neighbourhood and opens a node by keyboard | Elementary | Editor | B | `Graph_FocusOnCreatedTree_OpensNodeByKeyboard(one-execution)` |
| GRA-OVR-02 | 56 | Arrow keys move along the links, Enter opens the annotation and Escape closes it | Medium | Editor | B | `Graph_ArrowKeys_MoveAlongLinksAndOpenNode(one-execution)` |
| GRA-OVR-03 | 57 | On a phone the legend is a Types popover, the toolbar is icon-only and a node's detail covers the graph | Medium | Editor | B,Ph | `Graph_PhoneLayout_CollapsesLegendAndCoversGraph(one-execution)` |

### Legend (`GraphLegendTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| GRA-LEG-01 | 58 | Hiding types removes their nodes, survives a catalog reload, and the legend brings them back | High | Editor | B | `GraphLegend_HideTypes_RemovesNodesUntilShownAgain(one-execution)` |
| GRA-LEG-02 | 59 | Enter on a focused legend chip toggles its type while a node is open | Low | Editor | B,D | `GraphLegend_EnterOnChip_TogglesTypeWithNodeOpen(one-execution)` |

### Focus and Filter (`GraphFocusTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| GRA-FOC-01 | 60 | Focus starts from the last opened annotation, the depth changes the neighbourhood and Show everything leaves it | High | Editor | B | `GraphFocus_FocusAndDepth_ChangeNeighbourhood(one-execution)` |
| GRA-FOC-02 | 62 | The filter adds its matches to the focus and keeps every node of the whole view | Medium | Editor | B | `GraphFocus_Filter_AddsMatchesAndKeepsWholeView(unconnected-responsibility)` |

### Toolbar (`GraphToolbarTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| GRA-TBR-01 | 91 | Layout, Fit and Reheat redraw the graph without changing its annotations, and Export PNG downloads it | Medium | Editor | B | `GraphToolbar_LayoutAndExport_KeepNodesAndDownloadPng(one-execution)` |
| GRA-TBR-02 | 94 | Open as list shows the drawn annotations in the grid | High | Editor | B | `GraphToolbar_OpenAsList_ShowsDrawnAnnotationsInGrid(one-execution)` |

### Node Detail (`GraphNodeDetailTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| GRA-DET-01 | 97 | A node's detail opens beside the graph, and its tabs, breadcrumb and close keep the graph's query | High | Editor | B | `GraphDetail_OpenByUrl_KeepsGraphQueryOnTabsAndClose(one-execution)` |
| GRA-DET-02 | 98 | Lineage, Show in list and Show in graph move between the graph and the list | Medium | Editor | B | `GraphDetail_LineageAndShowInList_SwitchListAndGraph(one-execution)` |
| GRA-DET-03 | 100 | Deleting a node from its detail removes it from the graph, and Undo brings it back | Medium | Editor | B | `GraphDetail_DeleteAndUndo_RemovesAndRestoresNode(one-context)` |
| GRA-DET-04 | 102 | An unknown node shows Annotation not found, and the old tab links of a node redirect to its configuration with their query | Low | Any | B | `GraphDetail_UnknownKeyAndOldTabs_ShowNotFoundAndRedirect(missing-subject)` |

### Create (`GraphCreateTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| GRA-CRE-01 | 128 | New in the Graph top bar creates an annotation and opens it in the graph | High | Editor | B | `GraphCreate_NewInTopBar_OpensAnnotationInGraph(one-subject)` |
| GRA-CRE-02 | 130 | The empty graph of a new project offers New annotation and Bulk create, and Bulk create draws the tree | High | Owner | B,P | `GraphCreate_BulkCreateInEmptyProject_DrawsTree(one-execution)` |
| GRA-CRE-03 | 133 | A Reader has no create actions on Graph | Medium | Reader | B | `GraphCreate_Reader_HasNoCreateActions(unused-view)` |
| GRA-CRE-04 | 136 | A create dialog left open on Graph does not reopen on Annotations after Back | Low | Editor | B | `GraphCreate_DialogLeftOpen_DoesNotReopenOnAnnotations` |

### Remembered State (`GraphMemoryTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| GRA-MEM-01 | 138 | Coming back to Graph through the navigation restores its URL state and hidden types until a reload | Medium | Editor | B | `GraphMemory_SidebarReturn_RestoresStateUntilReload(one-execution)` |

## Key-Values

### Create (`KeyValueCreateTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| KV-CRE-01 | 4 | Create a public key value and read it back | Elementary | Editor | B | `KeyValues_CreateAndRead(public-text-value)` |
| KV-CRE-02 | 15 | New key validates the key grammar and the value size | High | Editor | B | `KeyValues_NewKeyInvalidInput_ShowsFieldErrors(against-grammar-and-limits)` |
| KV-CRE-03 | 45 | New key with the name of an existing key shows a field error | Medium | Editor | B | `KeyValues_NewKeyExistingName_ShowsKeyError(one-key-two-values)` |
| KV-CRE-04 | 47 | A secret reference is validated and shows the Reference badge | Medium | Secrets | B | `KeyValues_NewSecretReference_ShowsReferenceBadge(key-vault-reference)` |

### Detail (`KeyValueDetailTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| KV-DET-01 | 48 | Edit a public value in place and save it | High | Editor | B | `KeyValues_EditPublicValue_SavesNewVersions(three-text-values)` |
| KV-DET-02 | 49 | The metadata and the binding source of a key | Medium | Editor | B | `KeyValues_BindingSource_ChangesCopiedBinding(public-text-value)` |
| KV-DET-03 | 51 | Unsaved changes ask before switching to Versions | Medium | Editor | B | `KeyValues_UnsavedChanges_AskBeforeVersions(saved-value-and-draft)` |
| KV-DET-04 | 53 | A concurrent change offers Reload or Overwrite | High | Editor | B | `KeyValues_ConcurrentChange_OffersReloadOrOverwrite(one-draft-two-other-values)` |

### Secrets (`KeyValueSecretTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| KV-SEC-01 | 84 | Create a Standard secret, reveal, copy and hide it | High | Secrets | B | `KeyValues_StandardSecret_RevealsCopiesAndHides(standard-secret)` |
| KV-SEC-02 | 85 | A revealed secret is masked again after 60 seconds | Low | Secrets | B | `KeyValues_RevealedSecret_MasksAfterSixtySeconds(standard-secret)` |
| KV-SEC-03 | 86 | Set a new value for a secret, then make it public | High | Secrets | B | `KeyValues_SetNewSecretValue_SavesAndMakesPublic(standard-twice-then-public)` |
| KV-SEC-04 | 87 | Change the protection of a secret to HSM | Medium | Owner | B,P | `KeyValues_ChangeProtectionToHsm_KeepsValue(standard-to-hsm)` |
| KV-SEC-05 | 89 | A HYOK value is encrypted in the browser for the recipients | Medium | Owner | B,P | `KeyValues_HyokValue_EncryptsInBrowser(two-values-for-one-recipient)` |
| KV-SEC-06 | 90 | Bulk Change protection keeps the keys it could not change selected | Medium | Owner | B,D,P | `KeyValues_BulkChangeProtection_KeepsFailedSelected(public-pair-and-standard-secret)` |

### Versions (`KeyValueVersionTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| KV-VER-01 | 126 | A JSON value edited in the code editor: versions load on demand, View and Compare | Medium | Editor | B | `KeyValues_JsonVersions_LoadOnDemandAndCompare(json-flag-off-then-on)` |
| KV-VER-02 | 127 | Reveal and compare secret versions | Medium | Secrets | B | `KeyValues_SecretVersions_RevealAndCompare(two-standard-values)` |

### List (`KeyValueListTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| KV-LST-01 | 129 | Search, level filter and the query kept by the detail | Medium | Owner | B,P | `KeyValues_SearchAndLevelFilter_NarrowTheList(public-pair-and-standard-secret)` |
| KV-LST-02 | 131 | The row menu copies the key and the binding and opens the detail | Medium | Owner | B,D,P | `KeyValues_RowMenu_CopiesAndOpens(public-pair-and-standard-secret)` |
| KV-LST-03 | 134 | Switching the project drops the key, the selection and the secrets opt-in | Low | Owner | B,D,P | `KeyValues_SwitchProject_DropsKeySelectionAndOptIn(public-text-value)` |

### Lifecycle (`KeyValueLifecycleTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| KV-LIF-01 | 164 | Delete a key from the row menu and restore it from the Deleted keys | High | Owner | B,D,P | `KeyValues_DeleteFromRowMenu_RestoresFromDetail(public-text-value)` |
| KV-LIF-02 | 165 | Remove keys for good with Delete permanently and Purge | Medium | Owner | B,D,P | `KeyValues_DeletePermanentlyAndPurge_RemoveForGood(two-public-pairs)` |
| KV-LIF-03 | 167 | Bulk delete and bulk restore of selected keys | Medium | Owner | B,D,P | `KeyValues_BulkDeleteAndRestore_ReturnsKeys(two-public-pairs)` |
| KV-LIF-04 | 168 | New key over a deleted key continues its versions | Low | Owner | B,D,P | `KeyValues_NewKeyOverDeleted_ContinuesVersions(one-key-two-values)` |

### Import and Export (`KeyValueImportExportTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| KV-IEX-01 | 189 | Import .env lines and mark the password key as a secret | High | Secrets | B | `KeyValues_ImportDotEnv_MarksPasswordAsSecret(host-and-standard-password)` |
| KV-IEX-02 | 190 | Import a key/value document from a file, then a flat JSON plan of create, update and unchanged | Medium | Secrets | B | `KeyValues_ImportDocumentThenFlat_PlansEachAction(one-unchanged-one-updated-one-created)` |
| KV-IEX-03 | 191 | Import refuses unreadable text and invalid keys | Medium | Editor | B | `KeyValues_ImportUnreadableText_StaysOnSource(plain-text-and-one-invalid-key)` |
| KV-IEX-04 | 193 | Replace under a prefix deletes the unlisted keys; Undo deletes restores them | Medium | Owner | B,P | `KeyValues_ImportReplaceUnderPrefix_UndoRestores(one-kept-one-dropped)` |
| KV-IEX-05 | 194 | Export .env, flat JSON and the key/value document without secret values | High | Owner | B,P | `KeyValues_ExportWithoutSecrets_LeavesSecretsOut(public-pair-and-standard-secret)` |
| KV-IEX-06 | 195 | Export with secret values on request | Medium | Owner | B,P | `KeyValues_ExportWithSecrets_IncludesValues(public-pair-and-standard-secret)` |

### Roles (`KeyValueRoleTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| KV-ROL-01 | 212 | A Reader sees Values store read-only and can export it | Medium | Reader | B | `KeyValues_Reader_SeesReadOnlyStore` |
| KV-ROL-02 | 213 | A Contributor creates and edits only public keys | Medium | Contributor | B | `KeyValues_Contributor_CreatesPublicKeysOnly(two-public-values-and-a-password-line)` |

## Settings

### Project and Roles (`SettingsProjectTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| SET-PRJ-01 | 17 | Settings page shows every section of the project for an Administrator | Elementary | Admin | B | `Settings_OpenAsAdministrator_ShowsEverySection` |
| SET-PRJ-02 | 39 | Administrator changes the project description and it shows on the organization overview | High | Owner | B,P | `Settings_SaveDescription_ShowsOnOrganizationOverview(501-and-500-characters)` |
| SET-PRJ-03 | 41 | A Reader sees the project settings read-only | High | Reader | B | `Settings_OpenAsReader_ShowsEverythingReadOnly` |
| SET-PRJ-04 | 61 | A Contributor sees the project settings read-only | Medium | Contributor | B | `Settings_OpenAsContributor_ShowsProjectSettingsReadOnly` |

### Shared Settings (`SettingsSharedTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| SET-BRW-01 | 65 | The project's default time zone is saved for everyone, and new annotations start and are saved in it | High | Owner | B,P | `Settings_DefaultTimeZone_NewAnnotationStartsInIt(tokyo)` |
| SET-BRW-02 | 78 | The project's date format changes how dates are shown | High | Owner | B,P | `Settings_DateFormat_ChangesShownDates(dotted-format)` |
| SET-BRW-03 | 88 | The project renames, recolors and re-icons an annotation type for everyone | High | Owner | B,P | `Settings_CustomizeType_ShowsOnTemplates(execution-as-red-job-with-rocket)` |
| SET-BRW-04 | 108 | A type's plural needs a name, and one type or all types can be reset | Medium | Owner | B,P | `Settings_ResetTypes_RestoresBuiltInNames(batch-subject-and-gray-long-unit)` |

### Preferences (`SettingsPreferencesTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| SET-PRF-01 | 118 | Preferences are kept in this browser and 'Reset preferences' restores the defaults | Medium | Any | B | `Preferences_ChangeAndReset_RestoresDefaults(comfortable-yaml-and-a-type-name)` |
| SET-PRF-02 | 124 | A personal date format in Preferences wins over the project's | Medium | Owner | B,P | `Preferences_PersonalDateFormat_WinsOverProject(us-format-over-dotted-format)` |
| SET-PRF-03 | 137 | Personal type names in Preferences win over the project's on Templates and Annotations | Medium | Owner | B,P | `Preferences_PersonalTypeName_WinsOverProject(run-over-red-job)` |

### Machine Authentication (`SettingsMachineAuthenticationTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| SET-MAC-01 | 157 | Administrator changes the credential kinds, the default kind and the certificate lifetime | High | Owner | B,P | `MachinePolicy_ChangeKindsAndLifetime_IsKept(certificate-by-default-for-30-days)` |
| SET-MAC-02 | 158 | Anyone downloads the CA certificate as PEM | Medium | Any | B | `CertificateAuthority_Download_SavesPem` |

### Secrets Policy (`SettingsSecretsPolicyTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| SET-SEC-01 | 166 | Giving secrets to more machines asks first; Cancel keeps the limit and the confirmed change is kept | High | Owner | B,P | `SecretsPolicy_MoreMachines_AsksFirstAndIsKept(federated-machines)` |
| SET-SEC-02 | 170 | Disabling a level that keys still use shows the counts per view | High | Owner | B,P | `SecretsPolicy_DisableLevelInUse_ShowsCountsPerView(standard-secret)` |
| SET-SEC-03 | 179 | A customer key can be saved, but BYOK cannot be allowed before it is verified | Medium | Owner | B,P | `SecretsPolicy_AllowByokUnverified_IsRefused(byok-with-unverified-key)` |
| SET-SEC-04 | 186 | HYOK is allowed once a recipient exists, becomes the default level and protects its last recipient | High | Owner | B,P | `SecretsPolicy_AllowHyok_ProtectsLastRecipient(hyok-with-one-recipient)` |
| SET-SEC-05 | 188 | Saving a secrets policy that another writer changed meanwhile is refused | Low | Owner | B,P | `SecretsPolicy_SaveStalePolicy_IsRefused(recipient-of-another-writer)` |

### Keys and Recipients (`SettingsKeysRecipientsTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| SET-KEY-01 | 197 | Administrator rotates the Standard key after confirming | Medium | Owner | B,P | `SecretKeys_RotateStandardKey_ShowsNewVersion(standard-secret)` |
| SET-KEY-02 | 211 | Administrator adds, disables, enables and removes a recipient, and invalid keys are refused | High | Owner | B,P | `Recipients_AddDisableRemove_RefusesInvalidKeys(no-key-2048-bits-then-3072-bits)` |
| SET-KEY-03 | 215 | Allowing HSM creates the HSM key, which an Administrator rotates | Medium | Owner | B,P | `SecretKeys_AllowHsm_CreatesAndRotatesHsmKey(hsm)` |

## Monitoring

### Monitor Page (`MonitorTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| MON-PAG-01 | 7 | Monitor opens on Usage and switches to Audit through the tabs | Elementary | Admin | B | `Monitor_SwitchTabs_ShowsUsageAndAudit(key-without-events)` |
| MON-PAG-02 | 9 | Monitor is for Administrators only | High | Reader | B | `Monitor_OpenAsReader_ShowsAdministratorsOnly` |
| MON-PAG-03 | 10 | The usage report follows the chosen date range and refuses a reversed one | Medium | Admin | B | `MonitorUsage_ChangeRange_ShowsReportOfRange(previous-month)` |
| MON-PAG-04 | 11 | Old Usage and Audit links open the Monitor tabs | Medium | Admin | B | `Monitor_OpenOldLinks_OpensTheirTabs(unknown-tab)` |

### Audit Trail (`MonitorAuditTests`)

| Reference | Testiny | Title | Priority | Role | Mode | Test |
|---|---|---|---|---|---|---|
| MON-AUD-01 | 25 | Creating and revealing a secret is recorded in the audit trail | High | Admin | B | `MonitorAudit_CreateAndRevealSecret_RecordsBothEvents(standard-secret)` |
| MON-AUD-02 | 29 | Audit filters narrow the events by operation, view and dates | Medium | Admin | B | `MonitorAudit_ApplyFilters_NarrowsEvents(yesterday-and-today)` |
| MON-AUD-03 | 32 | Project-wide secret changes and an export with secret values are recorded in the audit trail | High | Owner | B,P | `MonitorAudit_ProjectSecretChanges_AreRecorded(secret-and-recipient)` |

## Tests without an input model

Every other test takes its data from the JSON model of its class (`<Class>.json` next to `<Class>.cs`), and the Test column names its variant. The tests below create, enter and generate nothing, and pick nothing as their parameter (two only walk through choices, the presets of New machine and the themes), so they have `[NoInputModel("<reason>")]` instead. `CaseListTests` (category `Checks`) holds this table, and the Test column above, to the code:

| Reference | Testiny | Test | Reason |
|---|---|---|---|
| ACC-SGN-01 | 1 | `SignInTests.SignIn_ShowsOrganizations` | It only opens the Organizations page and looks at the card of the target's organization. |
| ACC-SGN-02 | 12 | `SignInTests.SignIn_SignOutAndContinue_ReturnsToLastProject` | It only opens Annotations, signs out and signs in again as the same user. |
| ACC-SGN-03 | 13 | `SignInTests.SignIn_SignedOutDeepLink_ReturnsToThePage` | It only signs out, opens Configurations by its address and signs in again. |
| ACC-SGN-05 | 20 | `SignInTests.Account_Memberships_OpenTheProject` | It only opens the Account page, copies the account id it shows and follows a membership. |
| ACC-SGN-07 | 492 | `SignInTests.Onboarding_WelcomeAndResidency_StateEuHostingAndSubProcessors` | It only opens the welcome and residency steps of the onboarding and reads their texts and links. |
| ACC-SGN-08 | 493 | `SignInTests.Onboarding_Security_ExplainsSafeguardsAndLinksToDetails` | It only opens the security step of the onboarding and reads its texts and links. |
| ACC-SGN-12 | 497 | `SignInTests.Onboarding_NoExhibition_HasFourSteps` | It only turns the mock's exhibition off, clicks through the steps of the onboarding and opens the address of the missing step. |
| ACC-SGN-13 | 498 | `SignInTests.Onboarding_SignOut_ReturnsToSignIn` | It only opens the security step of the onboarding and signs out. |
| ACC-MEM-01 | 50 | `MemberTests.Members_ProjectPage_LocksOwnRoleAndHighlights` | It only opens the project's Members page and looks at the own row and the roles legend. |
| ACC-MEM-04 | 55 | `MemberTests.Members_Contributor_ShowsNoAccess` | It only opens the Members page as a Contributor and looks at its No access states and the roles legend. |
| ACC-MEM-05 | 512 | `MemberTests.Members_ContributorLeavesProject_LosesAccess` | It only leaves the acting role's project from its Settings and opens the project again. |
| ACC-MEM-06 | 513 | `MemberTests.Members_VisitorLeavesExhibition_OffersItAgain` | It only joins the exhibition from Organizations and leaves it again from its Settings. |
| ACC-MYI-02 | 106 | `MyInvitationTests.MyInvitations_InvitedNewUser_JoinsProject` | It only accepts the one invitation that the mock's invited scenario holds, and the agreements that the app then asks for. |
| ACC-MCH-03 | 139 | `MachineTests.Machines_Presets_ReplaceScopes` | It only clicks the presets and the scope checkboxes of New machine, which it cancels. |
| ACC-MCH-08 | 163 | `MachineTests.Machines_Reader_ShowsNoAccess` | It only opens the Machines page as a Reader and looks at its No access state. |
| ACC-AIA-02 | 587 | `AiAppTests.AiApps_Revoke_EndsTheAccessAndIsAudited` | It only allows the one request that waits in the mock, revokes it on the Account page and reads the audit. |
| ACC-AIA-05 | 590 | `AiAppTests.AiApps_SignedOutLink_ReturnsToTheRequest` | It only signs out, opens the link of the request that waits in the mock and signs in again. |
| ACC-AIA-06 | 591 | `AiAppTests.AiApps_RoleTooLow_CannotAllow` | It only opens the link of the request that waits in the mock, whose project the person is taken out of meanwhile, and looks at what the page still offers. |
| ACC-AIA-07 | 592 | `AiAppTests.AiApps_DeletedProject_IsRefusedWithTheReason` | It only opens the link of the request that waits in the mock, whose project is deleted meanwhile, and looks at the refusal. |
| ORG-ORG-03 | 510 | `OrganizationTests.Organization_JoinExhibition_OpensItAsReader` | It only joins the exhibition from Organizations and looks at its project. |
| ORG-PRJ-03 | 28 | `ProjectTests.Project_CreateWithoutOrganizationRole_IsDisabled` | It only opens Organizations and an organization's overview as a member of one project, and looks at them. |
| ORG-VEW-04 | 37 | `ProjectViewTests.Views_Reader_ListsWithoutManagingActions` | It only opens Views as a Reader, looks at the rows and follows the link of the default view. |
| ORG-VEW-05 | 38 | `ProjectViewTests.Views_Contributor_ComparesWithoutManaging` | It only opens Views as a Contributor and looks at the rows and their Compare links. |
| ORG-DEL-07 | 541 | `DeletionTests.Deletion_BelowOwner_NoDangerZoneOrOrganizationSettings` | It only opens the settings of the project and of the organization and the navigation as a Reader, and looks at them. |
| NAV-MNU-01 | 6 | `NavigationMenuTests.Navigation_MobileMenu_OpensPages` | It only follows the links of the navigation menu and looks at the pages they open. |
| NAV-MNU-06 | 33 | `NavigationMenuTests.Sidebar_Unpin_MovesMenuBehindButtonAndIsKept` | It only unpins the sidebar, follows a link of its menu and pins it again with the palette's action. |
| NAV-MNU-07 | 35 | `NavigationMenuTests.Sidebar_IconRail_ExpandsCollapsesAndToggles` | It only expands and collapses the sidebar, by its buttons, by the width of the window and by its key. |
| NAV-CTX-03 | 70 | `NavigationContextSwitcherTests.ContextSwitcher_PickOrganization_OpensOverview` | It only opens the organization menu of the context switcher and follows its items. |
| NAV-PAL-03 | 76 | `NavigationCommandPaletteTests.Theme_SwitchInPaletteAndAccount_IsKept` | It only switches the browser's theme through its three options, in the palette and on the Account page, and looks at the page. |
| NAV-KEY-01 | 115 | `NavigationShortcutTests.Shortcuts_Help_OpensFromKeyUserMenuAndPalette` | It only opens the help of the keyboard shortcuts by its key, the user menu and the palette's action, and looks at it. |
| NAV-RTE-03 | 120 | `NavigationRoutingTests.Routing_Home_OpensLastContext` | It only opens the home link and addresses of the app and looks at where they lead. |
| NAV-RTE-05 | 122 | `NavigationRoutingTests.Routing_OldProjectLinks_OpenTheirSections` | It only opens three old addresses of the project and looks at the sections they lead to. |
| ANN-ROL-03 | 226 | `AnnotationRoleTests.AnnotationAccess_Reader_SeesDetailReadOnly` | It only opens the first annotation of the Reader's project and looks at what a Reader may not change. |
| CFG-ROL-03 | 233 | `ConfigurationRoleTests.Configurations_Reader_SeesConfigurationReadOnly` | It only opens the first configuration of the Reader's list and looks at it read-only. |
| MOD-TAB-01 | 14 | `ModelingTabsTests.Modeling_OpenTabs_EachTabOpensItsPage` | It only opens the tabs of Modeling by clicks, browser Back and the keyboard, and looks at their pages. |
| MOD-TAB-03 | 42 | `ModelingTabsTests.Modeling_Reader_BrowsesReadOnly` | It only opens the tabs and two details of Modeling as a Reader and looks at what they offer. |
| MOD-TAB-05 | 44 | `ModelingTabsTests.Modeling_ReturnFromOtherSection_RestoresLastTab` | It only turns on Show cascaded, opens a template, moves between Modeling and other sections, and looks at what comes back. |
| GRA-CRE-04 | 136 | `GraphCreateTests.GraphCreate_DialogLeftOpen_DoesNotReopenOnAnnotations` | It only opens the New annotation dialog on Graph, goes back in the browser while it is open, and opens and cancels it on Annotations. |
| KV-ROL-01 | 212 | `KeyValueRoleTests.KeyValues_Reader_SeesReadOnlyStore` | It only opens the values store as a Reader, looks at its controls and downloads the export. |
| SET-PRJ-01 | 17 | `SettingsProjectTests.Settings_OpenAsAdministrator_ShowsEverySection` | It only opens the project's Settings as an Administrator and looks at its sections and controls. |
| SET-PRJ-03 | 41 | `SettingsProjectTests.Settings_OpenAsReader_ShowsEverythingReadOnly` | It only opens the project's Settings as a Reader and looks at the read-only cards. |
| SET-PRJ-04 | 61 | `SettingsProjectTests.Settings_OpenAsContributor_ShowsProjectSettingsReadOnly` | It only opens the project's Settings as a Contributor and looks at the read-only cards. |
| SET-MAC-02 | 158 | `SettingsMachineAuthenticationTests.CertificateAuthority_Download_SavesPem` | It only downloads the CA certificate from Settings and reads the file. |
| MON-PAG-02 | 9 | `MonitorTests.Monitor_OpenAsReader_ShowsAdministratorsOnly` | It only opens Monitor and the old link of Audit as a Reader and looks at the empty state. |

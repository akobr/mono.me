# Administration UI

The Administration UI is the browser application for the 2S Platform. Use it to browse and edit the annotation catalog and its configuration, and to manage who and what may use a project. It talks to the same API as the [`sform` CLI](using-the-platform) and the SDKs, with your own account, and shows only what your role allows.

## Signing in and the first project

You sign in through AuthKit. When you sign in for the first time, the UI checks for invitations:

- **You were invited:** the invitations page lists the projects you can join.
- **You were not invited:** onboarding takes you through five short steps. Move between them with **Next**, **Back**, the step list or the browser's back button; nothing is saved before the last step.
  1. **Welcome** introduces the platform with its motto and its pricing: the platform is free to use while its pricing takes shape, and the pricing, when it comes, will be based on usage, not on seats, with a generous free tier, and announced well in advance. **Documentation** opens the [introduction](introduction).
  2. **Residency** says where your platform's data lives: all customer data, configuration, secrets and machine access are stored and processed only in the EU (Sweden), and so is all AI data processing within the platform. It lists the sub-processors with their purpose and region; the entry of WorkOS says what it receives, and that 2S makes and records every authorization decision in the EU. Its links open the pages of cloud hosting and of the sub-processors.
  3. **Security** covers secrets (keys in an EU vault, your own key, or encrypted for one recipient), machines and pipelines (an mTLS certificate or a federated token instead of a stored password), people (WorkOS AuthKit signs you in and 2S alone decides what you may do; impersonation is blocked, secrets ask for a recent sign-in, and every change of access lands in an append-only audit log; bring your own SSO provider or host the platform yourself for an EU-only identity provider) and security testing. Its links open the security details, the authentication of machines and the self-hosting option.
  4. **Exhibition** is optional. Check **Show me the exhibition** to become a **Reader** of the platform's demo project, Fourth Wall Software, a fictional software house: you explore its annotations, configurations that resolve live, the graph that ties them together, and the schemas and templates behind them. You cannot change anything. A platform without an exhibition has no such step, and **Organization** is step 4.
  5. **Organization** asks for an organization and a first project, with an optional description of the project. You become their Owner. Above the buttons it asks **How do you sign up?**: **As a business** (a company, a sole trader, or for your employer) or **As a private person** (for yourself, outside any business); sole traders count as a business. Below it you confirm **I am at least 18 years old.** Neither **Create and continue** nor **Continue with the exhibition only** does anything until both are answered: each missing answer says so under it (**Choose how you sign up.**, **Confirm that you are at least 18.**), and the first one takes the focus.

     The line under the form follows your answer. Before you answer, creating an organization or joining the exhibition accepts the Customer License Agreement. As a business, it accepts the Customer License Agreement and the Data Processing Agreement. As a private person, it accepts the Customer License Agreement, and when the platform names a Privacy Policy, the line adds that it says how we handle your personal data, with a link to it. A private person doesn't accept the Data Processing Agreement. Each document is a link that opens the version the platform asks for now, and your account records that you accepted them, how you signed up, and that you confirmed your age (see [The agreements](#the-agreements)). If the agreements change while the page is open, nothing is created: the page says so, its links open the new versions, your entries stay, and you try again. A platform that asks for no agreements has no such line, no question and no age. When they can't be loaded, a warning offers **Retry**, and you continue once they load.

  With the exhibition checked, **Create and continue** also joins it, and a message offers **Open the exhibition**. **Continue with the exhibition only** joins it without an organization of your own; create one later with **New organization** on the organizations page. Skipped it? The organizations page offers it later too (see below).

After that, the address bar always names the context, like GitHub:

```text
/{organization}/{project}/{view}/annotations
```

The switcher at the top changes the organization, project or view and keeps the screen you are on. A link to an annotation or configuration opens the same screen for anyone with access to that project. The sidebar lists the screens of the view under **View · {view}**, so it always names the selected view, `default` included. The `default` view is the main view of the project, the one that serves production, so a purple **prod** badge follows its name in the sidebar, in the switcher and in the switcher's list of views. The project's **Views** page marks it **production**.

The sidebar always lists the pages of the view, project and organization you last worked in. They stay there on project pages (Settings, Members, …), on the organization overview, and on Organizations and Account. Opening a page of another view, project or organization updates the sidebar. A project you have not opened a view of yet shows its `default` view.

The browser remembers this context, and the address `/` opens it again.

The overview of an organization has a card for each of its projects you are a member of: the name, your role, the key and the first two lines of the project's description. Hover the description for the whole text. **New project** there (Owner of the organization) asks for the name and an optional description, and **New organization** on Organizations asks for the [type of the organization](#the-type-and-the-plan-of-an-organization), and for an optional project description with the first project. A description takes at most 500 characters.

While you are no member of the platform's exhibition, **Organizations** ends with its card, **The exhibition**: **Join the exhibition** makes you a **Reader** of the demo project and opens it, as the onboarding step does. A platform without an exhibition shows no card, and the card goes once you joined. To leave the exhibition, or any other project, use **Leave project** on its Settings.

**Annotations**, **Configurations** and **Graph** remember, per view, how you left them. When you leave one of these screens and come back, through the sidebar, the switcher or the command palette, it looks the same as before. The screen keeps:

- the filter, the open annotation or configuration, and its tab;
- on Annotations, the grid or tree mode, the expanded branches, the selected rows, the sort and the scroll position;
- on Configurations, the selected rows and the scroll position;
- on Graph, the layout, the focus, the hidden types, the dragged nodes, and the zoom and pan.

**Modeling** remembers, per view, its last tab, the open template or schema, and the query of the tab: **Show cascaded** on **Deleted**, the compared key and view on **Compare views**, and the **Edit** or **Versions** tab of the open template or schema. It also returns to the comparison of a selection, with its keys and its target view (see [Working with several views](#working-with-several-views)). Its sidebar entry and its entry in the command palette bring you back there. The switcher keeps the tab you are on, and the tab entries of the command palette and `G` then `T`, `S` or `E` open the tab they name.

Selecting the screen you are already on in the sidebar goes back to its start: the filter, the open annotation or configuration, the mode, the layout and the focus start over, and **Modeling** opens **Schemas**. The other things above stay as they were. The memory lasts until you reload the page or sign out. An address you type or open from a bookmark is shown as it is.

### Signing in again to confirm

Some actions need a recent sign-in, not only an open session: revealing, setting or exporting secret values, changing roles, removing members, inviting people, creating or resetting machines, their federation rules and shared certificates, and deleting, restoring and purging a project, an organization or a view (see [Deleting projects, organizations and views](#deleting-projects-organizations-and-views)). The platform counts a sign-in for 10 minutes unless the deployment sets another window. When yours is older, the UI asks you to **Confirm it's you**, once however many requests failed:

- Confirming signs you in again. The sign-in page asks you to authenticate even while you are still signed in, with a second factor where the environment requires one, and brings you back to the page you were on.
- The page loads again, so what you were reading shows with its secret values, and a reveal you asked for is repeated once. A change is never repeated for you: the toast **You signed in again** reminds you to repeat it if it did not finish.
- Unsaved changes on the page are lost, and the dialog says so first. Credentials shown once that appear while it is open count too: the dialog adds the note, and your next click on **Sign in again** goes. Before you type something the sign-in would lose, such as a new secret value, a new machine, an invitation, a role change or the name that confirms a deletion, the UI checks your sign-in and asks first.
- A bulk delete deletes every key it can first and keeps the others selected, then asks once.
- Cancelling leaves the screen and its error as they are.
- When the new sign-in still does not count, the dialog says **Your sign-in could not be confirmed** and asks you to sign out and sign in again, instead of sending you to the sign-in page once more.

**Resolved** of a configuration says **Secret values are hidden** when your role gives them but your sign-in is too old: they stay as their bindings until you confirm it's you, from the same alert. The age of your sign-in is an estimate by your browser's clock: close to the end of the window the alert says **Secret values may be hidden**, and a clock that is far off can be wrong either way.

### The agreements

The platform records which versions of the Customer License Agreement and the Data Processing Agreement your account accepted, when, how, and whether you signed up as a business or as a private person. A business accepts both; a private person accepts the Customer License Agreement only, and the Privacy Policy covers their personal data. Creating an organization or joining the exhibition in onboarding accepts the current versions for your answer. An account that hasn't accepted them is asked once, the next time you open the UI: an account created before the record or through an invitation sees **Accept the agreements**, and one that accepted earlier versions sees **Our agreements changed**. An account created before the record or through an invitation counts as a business.

- The question lists the documents of your account with their links and versions, and the date from which a new version applies while that date is still ahead: both agreements for a business; for a private person the Customer License Agreement, and the Privacy Policy as a link only. A private person isn't asked about a new version of the Data Processing Agreement.
- It can't be closed. **Accept and continue** records your acceptance and leaves you on the page you opened; **Sign out** leaves without it. It doesn't ask your age again.
- If the versions change again while it is open, it shows the new ones and asks again.
- When the agreements can't be loaded, the UI asks nothing until you open it again.

The account page lists every acceptance under **Agreements**, newest first: the versions, whether you accepted as a business or as a private person, the time, and how you accepted them (when you created your organization, joined the exhibition, signed in, or switched to business). The card says how you signed up: **You signed up as a business.** or **You signed up as a private person.**

- **Switch to business**, for a private person while the platform asks for agreements, opens a confirmation that names the Data Processing Agreement with its version and link, next to the Customer License Agreement. **Sign up as a business** accepts both, and your account is a business customer's from then on. If the versions change while the confirmation is open, it shows the new ones and you sign up again.
- A business account reads **To change to a private person, ask the operator of the platform.**: only the operator changes it.

The card says **You haven't accepted the agreements yet.** while the platform asks for agreements and your account has accepted none. A platform that asks for no agreements shows neither the question nor the card, unless your account accepted some before.

### The type and the plan of an organization

An organization is **Personal**, for yourself outside any business, or **Commercial**, for a company, a sole trader, or your employer. You can have one personal organization, and any number of commercial ones. Its overview shows the type next to the name.

**New organization** on Organizations asks for the **Type**, with **Commercial** selected. If you signed up as a private person, you can create only a personal organization: **Commercial** is disabled, and a link below it leads to your account page, where you [switch your account to business](#the-agreements) first. When you have a personal organization already, the dialog says so and creates nothing. The organization you create with your account gets the type of your answer there: personal for a private person, commercial for a business.

**Switch to commercial**, on the overview of a personal organization, is for its Owner. A confirmation says what happens: the organization becomes a commercial one, and its personal plan, if it has one, ends. It gets the free commercial plan then, which can include less than the personal one: nothing new can use what is missing, and machines of a missing kind stop working after a while. Only the operator of the platform can change it back. A private person sees a link to the account page instead of the button.

Not every organization can use everything. **Plan and features**, below the projects, shows every member the plan of the organization, the day it ends if it has one, and a line for each feature, such as federated machines, machines with a certificate, or BYOK secrets:

| Status | Meaning |
| --- | --- |
| **Included** | The plan has it. |
| **Add-on** | The operator of the platform added it to the plan. |
| **Not in the plan** | You can't create anything new with it. **Can be added** says that the operator can add it, and **Existing machines work until** names the last day of the machines you have. |
| **Not offered** | This platform doesn't have it, whatever the plan. Not every platform lists these features. |

A feature with an end shows the day it ends. To change the plan or to add a feature, ask the operator of the platform.

- On a platform without plans, the section is called **Features**: every organization can use everything that the platform offers, and a feature is **Available** or **Not offered**.
- When the plan can't be read, the section says what counts until it can: the last known plan, or, without one, the free plan for anything new, while what exists keeps working.

## The catalog

**Annotations** lists the catalog of the view in two modes:

- **Grid:** sortable, resizable columns.
- **Tree:** by subject or by responsibility.

The catalog shows every status: active, disabled, scheduled and expired, each with its badge. The API returns only active annotations unless it is asked for the others, and the admin UI always asks; filter with `is:active` to see what services see. Deleted annotations are on the **Deleted** tab of **Modeling**.

The catalog loads in the background, one list per annotation type. A strip above the list shows how far it is, for example "Loaded 1,240 annotations, 3 of 7 types…", with a bar. When you come back to a view, the catalog you saw last is shown at once while a fresh one loads ("Refreshing: …"), and **Reload the catalog** loads it again. A load always ends:

- When nothing could be loaded, the page says "The catalog could not be loaded", with **Retry**. A first load that fails part-way shows this too, not the types it got: a catalog with whole types missing would mark their annotations as missing elsewhere.
- When a refresh fails, the catalog you had stays, with "The catalog could not be refreshed" and **Retry** above it. **Graph** does the same.

A request that the API does not answer in time fails instead of loading forever, and its message says how long the API was given ("The Storyteller API did not answer within 30 s"). A list or a detail that cannot load shows the error with **Retry**, titled "The API did not answer in time" unless the screen names what failed (as the catalog does above). A change that runs out of time says "The API did not answer in time; the change may have been saved": the API may still apply it, so reload and check before you make it again (a repeated new value of a key would add a second version). A read may take 30 seconds and a change 2 minutes; the upload of an import and the download of an export may take 10 minutes.

The tree shows only subjects, or only responsibilities, at the root, with every path down to their descendants:

| Perspective | Paths |
| --- | --- |
| By subject | subject › context › execution › unit of execution<br>subject › usage › execution › unit of execution |
| By responsibility | responsibility › unit › unit of execution<br>responsibility › usage › execution › unit of execution |

So an annotation with two parents appears under both of them, for example an execution under its context and under its usage. Checking the box of one of its rows selects the annotation for the bulk actions, so all its rows are checked. The bulk actions (**Enable**, **Disable**, adding or removing a **Label**) change only that field of each selected annotation, so other changes made meanwhile are kept, and they finish in the view where you started them, even if you open another one meanwhile. A label is added once, whatever its case, and an annotation deleted meanwhile is not brought back: it leaves the list, and the message names it apart from the annotations that failed to save. A parent missing from the catalog is shown as a "(missing)" row. With a filter, the tree keeps the matching annotations and the rows above them, dimmed.

The **Type** column, here and on **Configurations**, shows the full name of each type, with its icon and color, including the names from **Settings** and your Preferences. On a phone the list shows only the icon, to keep room for the name and key.

The rows of the grid and of the tree have checkboxes. With rows selected, Contributors and the roles above get the bulk bar above the list. It shows how many rows are selected, with these actions:

- **Enable** and **Disable**;
- **Label**, which adds a label to the selected annotations or removes it;
- **Compare with view** and **Copy to view**, which work with another view of the project and keep the selection (see [Working with several views](#working-with-several-views));
- **Delete** (see [Deleting and restoring](#deleting-and-restoring));
- **Clear selection**.

The list on a phone has no checkboxes, so it has no bulk actions.

Selecting a row opens its detail from the right, over the list. The list keeps its scroll position, selection and filter, and the part you can still see stays usable: selecting another row switches the detail. Two buttons in the detail header change how it opens:

- **Pin** docks the detail beside the list. Drag the border between them to resize it, or focus the border and use `←` / `→`; a double-click restores the default width.
- **Full screen** opens the detail as a page of its own, in place of the list. Closing it brings the list back where you left it.

The UI remembers your choice and the width, and opens the next detail the same way. Configurations, templates, schemas and machines open their detail the same way.

The filter box takes words and qualifiers:

| Qualifier | Example | Meaning |
| --- | --- | --- |
| `type` | `type:exe,cnt` | Annotation types (codes or names) |
| `label` | `label:eu,us` | Any of the labels |
| `is` | `is:active`, `-is:disabled` | Status: active, disabled, scheduled, expired |
| `has` | `has:config` | Has a configuration, labels, values, docs or a description |
| `key` | `key:exe.*.payments.*` | Key prefix or pattern |
| `subject`, `responsibility`, `context`, `unit` | `subject:northwind` | A part of the key |
| `ancestor` | `ancestor:rst.invoicing` | Everything below an annotation |

Notes on the syntax:
- A comma means *or*, and `-` negates a term.
- Quotes keep spaces.
- Other words search the name, key, title and description.

On a phone, the **Filters** button opens the same filters as toggles in a bottom sheet.

The **detail** of an annotation has two tabs:

- **Annotation:** the fields as a form, or as JSON or YAML. The form starts with the type icon and the key, with the name in bold: they are part of the key and cannot be edited. Title, description and documentation link have the same limits as the API (200, 10,000 and 2048 characters). The description is Markdown, and its **Preview** tab renders it. You can use headings, lists, block quotes, code blocks, tables, links and images. Raw HTML is shown as text, and only `http(s)`, `mailto` and relative links work. For a unit, the form, JSON, and YAML also edit the unit type and the unit definition. The type menu suggests Time, Message, and Volume, and any other text is saved. A Time definition that does not have 5 or 6 fields shows a hint and can still be saved.
  Saving sends only the fields you changed, so a change someone else made to the other fields meanwhile is kept, and the form then shows both. **Labels** are saved as the whole list: when two people change the labels of one annotation at the same time, the later save decides them. A **Value** set to `null` is saved with every value you changed written whole, so in that save a change someone else made inside one of those values is replaced.
- **History:** who changed it and when, newest first. An update lists every field with its old and new value; the description only shows that it changed. Deletes, restores, configuration saves and restored configuration versions (**Configuration restored as v8 from v5**) are entries too, and a re-created annotation starts a new lifetime.

The header links to the configuration, drawn by where the configuration comes from:

| Link | Meaning |
| --- | --- |
| **Configuration · v7** | The annotation has its own values (version 7). The tooltip names what it also inherits. |
| **Inherited configuration** | No own values; it inherits from ancestors or type templates. |
| **No configuration** | Nothing applies to it. Contributors can create one from there. |

The configuration itself is edited on its own page (see Configuration). The header also shows when the annotation was created and last updated, and by whom.

**More actions** (**…**) in the header has **Show in graph** (on **Graph**, **Show in list**), **Copy link** and **Copy key**. Every role also gets **Compare with view**, and Contributors and the roles above **Copy to view** and **Delete** (see [Working with several views](#working-with-several-views)). A deleted annotation has none of these three.

The breadcrumb and **Lineage** show its ancestors in merge order.

**New** creates an annotation from its type and names. Its time zone (the zone of **Valid from** and **Expires**) starts as the project's default time zone from **Settings**, the same for everyone in the project when their browser knows that zone (a browser that does not starts in `UTC`), and the dialog lets you pick another one. Missing ancestors created with it get the same zone. **New** and **Bulk create** are on **Graph** too.

**Bulk create** creates many annotations from a list of keys, typed or pasted, one per line. A line that starts with a type code is that key (`rst.invoicing`). A line without a code is a [compact line](using-the-platform#writing-the-catalog), read by its number of parts: `northwind` is a subject, `northwind.invoicing` a usage, `northwind.invoicing.production` an execution, and four parts a unit of execution. Responsibilities, contexts and units need their code.

- Before anything is created, the dialog lists every line with the key it becomes and whether it is **New**, **Exists**, a **Duplicate** or **Invalid**, and counts the missing ancestors. An invalid line (a code with the wrong number of parts, an empty part, more than four parts without a code, or a tab, `/`, `\`, `?` or `#` in a name) blocks the create until you fix it, or until **Remove invalid lines** removes it.
- The missing ancestors are created with the keys, and keys that already exist are skipped, so the same list can be sent again, for example after an error.
- The new annotations get only their key and name: no title and no time zone. Add those, labels and configurations afterwards.
- One run takes at most 1,000 keys, sent 100 per request.
- On a phone, open it from the command palette (**Bulk create annotations**), or from the empty view on Annotations or Graph.

### Deleting and restoring

**Delete** moves the annotation and everything below it in the graph to **Deleted**, with their configuration. The toast after a delete says until when they can be restored and offers **Undo**. The bulk bar deletes the same way.

**Deleted**, a tab of **Modeling**, lists what was deleted, newest first: who deleted it, how many descendants went with it, and when it is purged automatically (after 90 days). **Show cascaded** lists every deleted annotation, with the key whose delete took it.

- **Show details**, in the menu of a row, shows the deleted annotation read-only, with its history.
- **Restore** brings back the annotation with its descendants; **Restore without descendants** brings back only the annotation. Missing or deleted ancestors come back with it. Restoring needs the Contributor role or a higher one.
- **Delete permanently** removes it for good, with its history. Only Administrators and Owners see it, and it asks you to type the key.
- Opening a deleted key shows when and by whom it was deleted, its history, and **Restore** for Contributors and the roles above.
- A Reader sees the list, **Show cascaded** and the details with the history. The rows have no checkboxes for a Reader, and there is no **Restore** or **Delete permanently**.

Creating an annotation whose key, or an ancestor's key, is deleted asks first: **Restore and update** brings back the deleted annotation with its configuration and history, and then writes only the title you entered (and the time zone, when the annotation had none) over it; **Create new** replaces it with an empty one. **Bulk create** asks the same for all its keys at once, and offers **Restore** instead of **Restore and update**, since it writes nothing over them.

The command palette (`Ctrl K` / `⌘ K`) finds annotations, pages, projects and actions, and switches the theme.

## Configuration

**New** on the **Configurations** page (Contributor or a higher role) starts a configuration. It lists the annotations of the view without their own configuration, so without a row on the page; pick one, and **Open editor** opens its configuration. There, **Create empty** creates it from an empty document and **Start from template** from the template of its type, as from the configuration link in the header of the annotation.

The rows of **Configurations** have checkboxes, as on **Annotations**. A click on a checkbox does not open the detail. The checkbox in the header selects the rows that the filter shows, and the rows that another filter hides stay selected. With rows selected, Contributors and the roles above get the bulk bar above the list, with the number of selected rows, **Compare with view**, **Copy to view** and **Clear selection** (see [Working with several views](#working-with-several-views)). The list on a phone has no checkboxes, so it has no bulk bar.

A configuration is edited:

- as a **form**, generated from the JSON Schema that applies to the annotation (a property's `description` is the field's help, in Markdown);
- or as **JSON** or **YAML**, with schema hints and validation as you type.

Values inherited from ancestors appear as placeholders; **Reset to inherited** removes your own value. A field can also hold a binding (`@config("/baseUrl")`) instead of a value: **fx** next to the field turns the value into an expression. The form shows bindings as expressions and does not validate them, because the platform evaluates them first. Under the expression, a line says what it reads, for example "Function config: Reads a value of the configuration being resolved", or points at a likely mistake, such as a `/` inside a path or an unquoted argument.

**fx** inside a binding field, and **fx Bindings** above the JSON and YAML editors, open the binding reference: the expression forms (paths, sources, function calls, text with expressions, math), the functions and sources this server has registered (secret sources are marked), and the JSON Logic and JSON-e object bindings. Every entry has examples to copy; in a field, **Use** puts the example into the value.

The JSON and YAML editors help with bindings too:

- Typing `@` in a string value lists the functions, the sources, and the text and math forms. Picking a function such as `config` writes the call with its quotes.
- Inside `@config("…")` the list offers the paths of this configuration; inside `@annotation("…")` the fields of the annotation's values, or of the ancestor named by the second argument; the second argument offers the ancestor types.
- Hovering a binding explains it, the same way as the line under a form field.

The header has the breadcrumb of the annotation detail, always by subject: the parents of the annotation up to its subject. **Lineage**, at its right, lists every ancestor in merge order, the order in which their configuration is inherited. Each ancestor, in the breadcrumb or in **Lineage**, opens its own configuration. **Annotation**, above the name, opens the annotation of this configuration. It does not keep the list filter. **More actions** (**…**) has **Copy link**, **Copy key** and **Compare with view**, and for Contributors and the roles above **Copy to view** (see [Working with several views](#working-with-several-views)).

**Effective** shows the merged document: the ancestors, the template of the type and the own document, read-only, as JSON or YAML. Its **Composition** view explains it like a blame view. The list above the document has every merge in the order applied: each ancestor's template and configuration, indented by its depth and listed before the ancestor that inherits it (marked `via <key>` when that is not the annotation itself), with its version and the number of values it set. A shared ancestor, such as the subject of an execution, appears once per branch and is marked **Applied again**. The gutter of the document shows, on each line, the step that set it, and hovering it names the document. Selecting a step highlights its lines; its paths are listed under it too. An ancestor opens its own configuration, a deleted one is marked **Deleted**, and a template opens in **Modeling**, for every role. A value that a later document repeats keeps the document that set it first. The view loads when you open it, and its address keeps it (`?show=composition`). When the effective document and the composition were read at different moments, a warning offers **Refresh**.

Saving sends only your changes. Two situations stop a save:

- **Schema violation:** the server rejected the document. The errors are listed at the fields, and an Owner or Contributor can still save with **Save anyway**.
- **Concurrent change:** someone else changed the same values in the meantime. The conflict dialog shows their version next to yours. You can reload theirs, copy yours, or overwrite.

When the API does not answer a save in time, the editor reads the configuration again before it tells you anything:

- **It holds your changes:** the save is done ("Configuration saved").
- **It does not, or it cannot be read:** "The API did not answer in time; the change may have been saved. Reload before saving again." Your changes stay in the editor, but the API may still be storing them: reload the page before you save again, so a change is not applied twice.

The editor shows its toast as soon as the save is stored; the version badge and the list follow a moment later.

**Versions** lists the history of a configuration, a template or a schema, also after it was deleted. Any two versions can be compared side by side, or in one column on small screens. Contributors and the roles above can restore a version that is not the current one and has not expired: **Restore** on its row, or **Restore this version** while it is open. After you confirm, its content is stored again as the newest version, so a bad change or a deleted document can be undone, and every version stays in the history. A restored version names the version it came from, and the annotation's **History** records the restore of a configuration version. Restoring a version whose content the current version already has changes nothing, and the toast says so. When the version fails the schema check (a configuration that violates its schema, or a schema that stored configurations would not comply with), the page lists the problems and offers **Restore anyway**. The configuration of a deleted annotation cannot be restored until the annotation is. **Compare views**, a tab of **Modeling**, shows the same key in two views. When the project has only one other view, it is already selected. When it has no other view, the tab is disabled, and the page says so when a link opens it. A view is never compared with itself. **Compare** on the **Views** page, shown to every role, opens **Compare views** of the default view with the view of its row. On the row of the default view, it is disabled, and its tooltip says why: the other views are compared with this one, or the project has no other view. **Compare views** compares the effective configuration of one key; to compare several keys at once, or annotations, and to copy them, see [Working with several views](#working-with-several-views).

**Templates** and **Schemas** are tabs of **Modeling** too. Templates hold the defaults per annotation type. Schemas define the form and the validation, for a type, for an annotation, or for the descendants of an annotation. A schema shows a form preview, and before you save a change it lists the configurations that the change would break. A schema that does not exist yet opens with a starter document and **Create**; the starter document is not an unsaved change until you edit it. Deleting a schema returns its editor to the starter document, and deleting a template shows that the type has no template, with **Create template**.

A Reader sees the templates and the schemas read-only, with their form previews and their versions: the editor has the badge **Read-only**, there is no **New schema**, **Create template**, **Create**, **Save**, **Revert**, **Delete** or **Restore**, and `Ctrl S` saves nothing. A schema that does not exist shows a Reader **No schema**, "This schema does not exist in this view, so it validates nothing.", instead of the starter document.

## Working with several views

A project has views: variants of its annotations and their configurations, such as `default`, the production view, and `staging`. Two actions bring a change from the view you are in to another view of the project: **Compare with view** shows what differs, and **Copy to view** copies it. Both are in four places:

- the bulk bar of **Annotations** and the bulk bar of **Configurations**, for the selected rows;
- **More actions** (**…**) of the annotation detail, also on **Graph**, and of the configuration detail, for that one key.

The view you are in is the **source**, and the other view is the **target**. Both actions follow the same rules:

- **Compare with view** only reads, so it is open to every role in **More actions**, and the comparison of a selection opens for every role, as **Compare views** does. **Copy to view** writes to the other view and needs the Contributor role or a higher one, as every change does; so do the bulk bars, which a Reader does not get. A Reader sees the comparison without any copy button. **Export & Import** moves a whole view as one zip and needs an Administrator (see [Export and import](#export-and-import)).
- They take at most 100 keys at once. With more rows selected, the bulk bar disables them and says "Select up to 100 to compare or copy them at once".
- In a project without another view they are disabled, with "The project has no other view".
- They keep the selection of the list, because they change no row of the view you are in.

### Comparing a selection

**Compare with view** opens the comparison of the selected keys, a page below the **Compare views** tab of **Modeling**:

```text
/{organization}/{project}/{view}/modeling/compare/selection?kind=configurations&to=staging&key=sbt.contoso&key=usg.northwind.invoicing
```

The page only reads: nothing changes in either view until you copy. It differs from **Compare views**:

| | Compare views | Comparison of a selection |
| --- | --- | --- |
| Keys | One, picked on the page | Up to 100: the selected rows, or the key of a detail |
| Documents | The effective configuration | Annotations, or configurations, own or effective |
| Left side | The view you are in | The target |
| Changed lines | Counted by the API, with buttons that jump from change to change | Counted in the browser, for every key |

The page reads like a pull request from the source into the target, with one section per key, in key order. Its title names the keys and the direction, for example "3 configurations: default → staging", with a link back to the list.

- **Sides:** the target is the old side (left, red, **−**, "now") and the source is the new side (right, green, **+**, "after a copy"). The page is where a copy starts, and a copy goes from the source to the target. With **Own**, the green lines are what a copy brings to the target. With **Effective**, the colors show only the direction: a copy moves own configurations, so an inherited line stays as it is (see **Effective differs** below).
- **Target view** lists the other views, with the **prod** badge when `default` is chosen. The only other view is preselected. With several, it is the view you last picked there or copied to in the project, until you reload the page.
- **Read again.** A comparison that you open again shows what it read before while it reads both views again; until a key is read, its copy button is off.
- **Swap views** opens the same comparison from the target, with the view you were in as its target. The view switcher does not turn a comparison around: it keeps only the tab, so it opens **Compare views** of the view you switch to.
- **Own** and **Effective** (configurations only): **Own**, the default, compares the documents stored for the keys themselves, which is what a copy moves. **Effective** compares the merged documents, which is what the two views read.
- **Auto**, **Split** and **Unified** set the layout of every diff. **Auto** shows the two sides next to each other from 1024 px and in one column below. **Expand all** and **Collapse all** open and close the sections.

The heading of a section shows the type, the key, the state and the changed lines (`+3 −1`). A click on it opens or closes the diff. Sections whose documents differ, or exist in one view only, start open. Beside the heading are **Open in {view}** for each view that has the document, and **Copy to {target}** when a copy would change the target.

The chips above the sections count the keys per state and filter the sections. A second click on the chosen chip shows every key again, and a state that no key has gets no chip.

| State | Meaning |
| --- | --- |
| **Different** | Both views have the document, and its content differs. |
| **Only in {source}** | Only the source has it. A copy creates it in the target. |
| **Only in {target}** | Only the target has it. A copy leaves it there. |
| **Identical** | Both views have it with the same content. |
| **Not in either view** | Neither view has it. |
| **Deleted in {target}** | The key is deleted in the target. **Deleted**, beside the heading, opens the **Deleted** tab of the target view. The key has no copy button: restore it there first. |
| **Effective differs** | With **Own**: the own configurations are the same, or neither view has one, and the effective documents still differ. It shows beside the state of the key. |
| **Failed** | A document could not be read. The section shows the error with **Retry**. |

With **Own**, three states name the own configuration: **Own configuration only in {source}**, **Own configuration only in {target}** and **No own configuration**. Such a key can still have its annotation and inherited values in that view.

What counts as the same content:

- **Annotations** are compared by what you can edit: the title, description, documentation link, labels, values, the disabled state, the validity with its time zone, and for a unit its type and definition. The order of the labels and the offset a date is written with are no difference. A field that is empty in one view and not set in the other is no difference either; inside the values, an empty value is a value. The key, the names and the stamps are not compared.
- **Configurations** are compared as documents. The order of the members is no difference. The order of the items of an array is a difference.

A section can have notes under its heading:

- "The annotation is not in {view}": that view has no annotation for the key of the configuration.
- "The own configurations are the same. The difference is inherited (ancestors, the template, key values), and a copy does not change it.": shown with **Effective**, for a key that **Own** marks **Effective differs**.
- "It holds a number beyond 2^53, which the browser cannot compare exactly.": the browser rounds such an integer, so the documents never count as **Identical**.

The address holds the kind, the target and the keys, and `content=effective` for **Effective**. You can reload it, bookmark it or send it to any member of the project. Two limits apply:

- **100 keys:** an address with more keys compares the first 100 and says "Only the first 100 keys are compared."
- **A long selection:** keys that do not fit in an address (more than about 1,500 characters, some 40 keys of executions) stay in the browser tab, and the address carries only their id (`set=…`). It still works after a reload of that tab, and in a tab that the browser duplicates from it, which gets a copy of the tab's storage. In another tab or browser, or after you sign out, the page says "The selection is gone. A comparison of many rows opens only in the browser tab that started it." A tab keeps its eight latest long selections.

### Copying to another view

**Copy to view** (Contributor or a higher role) opens a dialog. On the comparison page, **Copy {n} to {target}** opens it for the documents that the chosen chip shows and that a copy would change, and **Copy to {target}** of a section opens it for that one key. The target is then the compared view. When a copy would change none of the shown documents, the button is disabled and says "Nothing to copy".

- **Copy to** picks the target. The only other view is preselected. With several, it is the view you last picked for a comparison or a copy in the project, but never `default`: you pick the production view yourself.
- **When {target} already has it:** **Overwrite**, the default, replaces its content with the content of the source. **Skip** leaves it as it is. A document with the same content is left alone either way.
- **Copy missing annotations too** (configurations only, checked): a configuration needs its annotation. When the target does not have it, the annotation is copied first. Without the box, such a configuration is skipped.
- **Check** runs the copy without writing anything and lists what it would do with every document: **To create**, **To update**, **Unchanged**, **To skip** or **Fails**, with the reason. **Copy** then names what it writes, for example **Copy 5 to staging**, or says **Nothing to copy**. A change of the target or of an option discards the check. A check reads both views and decides as the copy does, but it does not ask the API: the schemas of the target and the API's other checks of a write run only when **Copy** writes, so a document that **Check** shows as **To update** can still fail.
- **Copy** copies the keys one after another, ancestors before their descendants. After a **Check**, it copies what the check showed: a document that changed since in the source or in the target is skipped, "It changed in {view} since it was checked." (unless the target holds the source's content by then, which is **Unchanged**). Check again to copy it. A document that the check could not handle (it failed there) is not written either: "The check did not show what a copy would do with it. Check again." The annotations that a configuration needs, and their missing ancestors, are created only as the check read them in the source.

What a copy moves:

| Selection | Copied | Not copied |
| --- | --- | --- |
| Annotations | The title, description, documentation link, labels, values, the enabled or disabled state and the validity with its time zone; for a unit, its type and definition. | Their configurations. |
| Configurations | The own configuration, as it is stored. | Inherited values, templates and schemas: they stay those of the target. |

An annotation that the target lacks is created with the ancestors that the target lacks too. They are copied from the source first, each as a row of its own in the result ("Missing ancestor of {key}."), so the target gets the ancestors of the source as they are. The annotation that a configuration needs is copied the same way ("Needed by its configuration."). A copy of configurations never changes an annotation that the target already has.

The production view takes one more step. With `default` as the target, the dialog warns "default is the production view" ("The copy changes what production reads."), and **Copy** stays disabled until a **Check** has shown what would change: "Check first: default is the production view."

While a check or a copy runs, the dialog stays open and says how far it is ("Copied 3 of 12…"). **Stop** ends it after the key that is under way. A stopped copy lists the keys it did not reach as **Skipped** ("Not copied, the copy was stopped.") and offers **Try again**, which returns to the options. A stopped check is discarded. The browser asks before you close or reload the tab during a copy.

The result, "Copied to {target}", counts the documents ("2 created, 1 updated, 5 unchanged, 1 skipped, 1 failed") and lists every one with its kind, key, outcome and reason. The key of a created or updated document opens it in the target view. **Compare with {target}** opens the comparison of the same keys, and **Done** closes the dialog. On the comparison page the dialog has no **Compare with {target}**: the page reads the target again, so what was copied shows as **Identical**.

What a copy does and does not do:

- **It never deletes.** An annotation or a configuration that only the target has stays, and no configuration is emptied. **Overwrite** replaces a document that both views have as a whole, so a value that only the target's document had goes with it.
- **It copies what is saved.** Unsaved changes in an open form or editor are not part of it.
- **It copies own configurations only.** A key without an own configuration in the source is skipped: "{source} has no own configuration for it."
- **It goes only to a registered view of the project,** so it never creates a view. The comparison page also compares with a view that exists only in data, but then it offers no copy: "{view} is not a view of this project". When the view stops being one while the dialog is open, the dialog says "{view} is not another view of this project" and copies nowhere: it does not fall back to another view.
- **Deleted keys are skipped.** A key that is deleted in the target, or below a deleted ancestor, is not written, because a write would re-create it with an empty configuration: "{key} is deleted in {target}. Restore it there first." The copy looks the key up again right before it creates an annotation, so a key deleted while the copy runs is skipped too.
- **Schemas are those of the target.** A configuration that does not satisfy them fails: "It does not satisfy the schema of {target}: …", with the first problem. The copy has no **Save anyway**; the editor in the target view has it.
- **Numbers beyond 2^53 are not copied.** The browser rounds such an integer, so the document fails: "It holds a number beyond 2^53. Copy it with Export & Import or sform."
- **Directives are not copied.** A configuration with a root member named `$remove` or `$patch` fails, because the first write to the target would run it as a directive.
- **One failed document does not stop the others.** No annotation is created below one that was not copied, though: "Its ancestor {key} was not copied." A failure that every key would meet, such as a sign-in that ended, ends the copy: the dialog shows the error above the documents handled so far, with **Try again**.
- **The target may change meanwhile.** From the comparison page, a document that changed in the target since the page read it is skipped: "It changed in {target} since it was compared." When it holds the content of the source by then, it is **Unchanged** instead. Either way its section reads the target again. A copy that finds the target changed between its read and its write fails that document: "It changed in {target} meanwhile. Copy it again." A configuration whose annotation went from the target meanwhile is skipped: "Its annotation is not in {target} any more." The guard has two gaps. An annotation that the API returns without a version stamp is updated without one, so an edit made between the read and the write is overwritten. And a first own configuration that another client writes into the target at the same moment is merged with the copy: the copy reads it back and, when it is not the source's document, fails with "{target} got its own configuration meanwhile, and the copy was merged into it. Check it there."
- **The dialog belongs to the view you are in.** When the view changes under it, by the browser's **Back** or by a link of the result that opens a document in the target view, the dialog closes: its check and its result were those of the other view.
- **Copying again is safe.** What was already copied is not written again: it comes back **Unchanged**.

## Graph

**Graph** draws the catalog as a layered network. Links point from ancestor to descendant, the direction in which configuration flows.

- **Opening the graph:** large views (more than 5,000 annotations) open on the neighbourhood of one annotation. **Show everything** draws the whole view, up to 20,000 annotations.
- **Mouse:**
  - Hover shows a summary, and a click opens the detail.
  - A double-click focuses on an annotation; drag pins a node.
  - The filter box adds matches to the focus, or dims the rest when the whole view is shown.
- **Keyboard:** the arrow keys move between connected annotations, and `Enter` opens one.
- **Toolbar:** Fit, Reheat (runs the layout again), the layered, force and radial layouts, **Export PNG**, and **Open as list**.
- **Legend:** the types with their counts. A click hides or shows a type. When every type is hidden, the graph says so below the legend, and **All types** shows them again.
- **Creating:** **New** and **Bulk create** are in the top bar, as on Annotations (Contributor or a higher role). A new annotation opens its detail next to the graph. The graph draws it when it shows it: not outside the neighbourhood of a focus, and not when its type is hidden.
- **Empty view:** a view without annotations has no legend. Its empty state offers **New annotation** and **Bulk create** to Contributors and higher roles.
- **Reloads:** **Reload the catalog** keeps the layout, the zoom and the dragged nodes. After **Bulk create**, or a **New** that also created missing ancestors, the catalog reloads too: the annotations already drawn keep their places, and the dragged nodes are released, as when the graph gets new nodes.

## Modeling

**Modeling**, in the sidebar of the view after **Graph**, has five tabs: **Schemas**, **Templates**, **Export & Import**, **Deleted** and **Compare views**. **Export & Import** is a tab of Administrators and Owners only, so Readers and Contributors get the other four. Each tab is a page of its own, at `/{organization}/{project}/{view}/modeling/{tab}`. The sidebar entry returns to the tab you left in the view, with its open template or schema and its query. Modeling opens **Schemas** the first time, when you select its entry while it is open, and from an address `…/modeling` you type or open from a bookmark. The browser's **Back** returns to the previous tab, and an unsaved template or schema asks before you leave it. **Compare views** is disabled when the project has no other view.

The comparison of a selection is a page below **Compare views**, at `…/modeling/compare/selection` (see [Working with several views](#working-with-several-views)). The **Compare views** tab is selected there, and a click on it opens **Compare views** itself. The sidebar entry returns to the comparison too, when it is the page of Modeling you left last.

The switcher keeps the tab when it changes the view or the project. From the comparison of a selection it opens **Compare views**. The command palette lists the tabs of your role after **Modeling**, and `G` then `T`, `S` or `E` opens **Templates**, **Schemas** or **Export & Import**. Links to the old addresses of the five pages still work: `…/{view}/schemas/type/exe`, for example, opens `…/{view}/modeling/schemas/type/exe`, and the query and the hash stay.

A Reader browses Modeling read-only: the schemas, the templates and their versions, the deleted annotations and the comparison of views, without the actions that create, edit, delete or restore them. The entry shows the lock of the other read-only screens, such as **Annotations**, and in the collapsed sidebar its tooltip says "Read-only for your role". The **Views** page shows **Compare** to every role, and the schema layers on the **Schema** tab of a configuration link to their schemas. These are the rules of the API and `sform` too: a Reader reads all of this, a change needs the Contributor role, and **Delete permanently**, the export and the import need the Administrator role (see [Export and import](#export-and-import)). **Compare with view** of the details and the comparison of a selection are open to every role as well, as they only read; the bulk bars and **Copy to view** need the Contributor role, as every change does.

## Export and import

**Export & Import**, a tab of **Modeling** (or `G` then `E`), moves the documents of a view as one zip: its annotations, schemas, templates and configurations. The page has an **Export** and an **Import** section, side by side, or one below the other on a phone. Below them is the result of the view's latest import. It needs the Administrator role or the Owner role on the project. A Reader or a Contributor who opens it, with a link or `G` then `E`, sees the notice "Administrators only" under the four other tabs of **Modeling**, none of them selected.

The **Export** section:

- Pick the kinds, all four by default, and the format:
  - **Folder of JSON files**: one folder per kind (`annotations/`, `schemas/`, `templates/`, `configurations/`) with the current documents, the earlier versions as version files, and `export.json`.
  - **Git repository**: the same folders checked out, and every version of a schema, template or configuration a commit by its author.
- The server builds the zip, and the browser downloads it when it is ready, named after the organization, project and view, with the date and the time in UTC. You can leave the page in the meantime: the download still starts, and a toast confirms it with the counts per kind.
- Never included: secrets, effective documents, the audit, the version history of annotations, and deleted annotations.

The **Import** section:

- Drop a zip, for example an edited export or a zipped clone of the repository. Each file's name tells its kind, so folders don't matter: `<key>.json` is an annotation, `<key>.conf.json` a configuration, `<type>.template.json` a template, and a name that ends in `.schema.json` a schema. Version files, `export.json` and hidden folders are ignored.
- Pick the kinds the import may write, all four by default.
- **Existing documents:**
  - **Overwrite** (the default): the archive's document replaces the stored one as a new version, an annotation is updated, and a deleted annotation is re-created with an empty configuration.
  - **Skip**: what the view has stays as it is, and only new documents are written.

  An equal document is left alone either way.
- **Store schemas and configurations that break each other** writes them with a warning. Without it, they fail, and the rest is imported.
- **Check** shows the outcome of every file without writing anything; **Import now** in its result then imports the same file with the same options. **Import** imports at once. Leaving the page doesn't stop an import: a toast reports its end, with a link back to the result.

An import writes the annotations first, ancestors before their descendants, then the schemas, templates and configurations. It checks a schema against the configurations the archive brings, so an archive can change both together. It never deletes what the archive lacks, and it never replays versions: only the current document of each file is imported.

**The result** counts the documents per kind and in total, with the files left out by the kinds and the ignored files. Chips filter the documents by kind, and by **Failed**, **Skipped** and **Warnings**. Every document that was not unchanged is listed with its kind, outcome, version, code, message and warnings, and links to its page when the view has it. On a phone, the table becomes a list. After a reload, the page shows the view's latest import again.

The CLI does the same with `sform story export` and `sform story import` (see [Configuration](configuration#export-and-import)). The API and the CLI follow the same rule: a user needs the Administrator role, and a machine, which has no role, the management scope `Configuration.Transfer` and, for each kind it includes, the read scope to export it or the scopes of writing it directly to import it:

| Kind | Export | Import |
| --- | --- | --- |
| Annotations | `Annotation.Read` | `Annotation.Write` and `Annotation.Manage` |
| Schemas | `Configuration.Read` | `Configuration.Write` and `Schema.Write` |
| Templates | `Configuration.Read` | `Configuration.Write` and `Template.Write` |
| Configurations | `Configuration.Read` | `Configuration.Write` |

## People, machines and settings

| Screen | Who | What |
| --- | --- | --- |
| Members | Administrator | Roles of the organization and of each project. Organization and project roles are independent. Only Owners grant Owner, and the last Owner stays. **Invite** in the top bar invites several people at once: type their addresses with spaces or commas between them, or paste a list (also one copied from a mail client). Everyone gets the same role and expiry. Below the members, **Invitations**: resend, revoke or copy the link. |
| Machines | Contributor (machines with secrets scopes: ContributorWithSecrets; with management scopes, shared certificates and trusted issuers: Administrator) | Credentials for services: runtime and management scopes, an optional annotation restriction (the machine then reaches only that annotation and its descendants), the credential kind and certificate lifetime (or, for a federated machine, its federation rules), reset and delete. Below the machines, **Shared certificates**: issue, revoke, expiry warnings; and **Trusted issuers**: the platforms whose tokens federated machines exchange. A Reader who opens the page or the detail of a machine by its address sees **No access** instead of the machines; **Retry** reads the role again, so a role granted since shows them. |
| Settings | Everyone (description, policies, time zone, date format and types: Administrator) | The description of the project, the project settings (the default time zone of new annotations, the date format, the names, colors and icons of the annotation types), the machine authentication policy, the CA certificate download and, in the **Secrets** section, how the key values of the project are protected and which machines get secrets. **Leave project**, under the Project card, removes your own membership after you confirm it, whatever your role; the only Owner of the project cannot leave, and its button says why. You come back only through a new invitation, or, for the exhibition, by joining it again on Organizations. The **Danger zone** at the end, for the Owners of the project and of its organization, deletes the project (see [Deleting projects, organizations and views](#deleting-projects-organizations-and-views)). |
| Organization settings | Owner of the organization | **Recently deleted**: the deleted projects of the organization, with **Restore** and **Delete now**; and the **Danger zone** with **Delete organization**. The menu shows the entry to the organization's Owners only; anyone else who opens the page by its address sees **Owners only**. |
| Monitor | Administrator | The **Usage** of the key values (totals, estimated charges, a daily chart) and the **Audit** trail of secrets and of changes of the project settings, one tab each. |
| Audit (organization) | Administrator of the organization | The access audit of the organization and its projects, newest first: who granted, changed or removed a role, who joined through an invitation, who created a project or changed its description, who made a personal organization commercial, who created, reset or deleted a machine or changed its federation rules, which machine renewed its certificate, who changed the machine authentication, the protection of secrets, a trusted issuer or a shared certificate, and who deleted or restored a project, the organization or a view, and when the purge removed it. Each record names its project (or the organization), the account, machine, issuer, certificate or view it changed, the value before and after (a long value or JSON opens in full from the button at its end), the person (with "via mcp" when the MCP server acted for them, followed by "(client …)" with the id of the client app they used it from, such as Claude or VS Code, when the API recorded one; a long id wraps) and the first characters of the correlation id, with a copy button. Filter by project, action, the exact id of a target, and a range of dates; **Load more** shows older records. Records are kept for two years by default; the deployment sets the retention in `AccessAudit:RetentionDays`, from 1 to 3650 days. In a deployment that existed before the audit, the records of members, projects and policies expire only after DbCreator has run once. Below Administrator of the organization itself (a role on a project is not enough) the page shows **Administrators only**. |

Role changes, removing someone else, invitations, new machines, resets, new federation rules, replacing a trusted issuer, shared certificates, and deleting, restoring and purging a project, an organization or a view need a recent sign-in: an older one asks you to [confirm it's you](#signing-in-again-to-confirm) first. Leaving a project and deleting a machine do not.

The **Project** card on Settings shows the description of the project to every member, or **No description**. Administrators edit it there instead: **Save description** stores the text trimmed, and saving an empty text removes the description. The organization overview shows the same text.

**Machine authentication** on Settings (Administrator) enables the credential kinds the project's machines may use: API keys, client certificates (mTLS), both together, client credentials of the identity provider, or federated tokens. It also sets the default kind and the default certificate lifetime of new machines. **New machine** on Machines preselects both, and lets you pick any other enabled kind and lifetime. Machines keep the kind they were created with; disabling a kind stops every machine that uses it until it is enabled again. The machine list and detail name the kind in words (`API key`, `Certificate and API key`, `Federated`), and the detail shows the certificate lifetime and when the certificate expires.

A kind can't be enabled when the platform doesn't offer it, or when [the plan of the organization](#the-type-and-the-plan-of-an-organization) doesn't include it. Its box is disabled then, and the text below it says why. Some platforms, such as the hosted one, don't show what they don't offer: then the box is not there, and neither are the settings that belong only to it, such as **Certificate authority** on a platform without certificates. Two kinds stay ticked in a project that has them already:

- **A kind that left the plan** can only be turned off: after you turn it off and save, you can't turn it on again. While it is on, its machines work until the day that Settings names. **Machines** and the detail of such a machine name the day too. After it, they say since when the machines don't work.
- **A kind that the platform turned off** stays in the project, and its box can't be changed. Its machines don't work now, and they work again once the platform offers the kind again. Until then none of them can be reset: the message says why.

**New machine** lists a kind that left the plan as disabled, with the reason, and doesn't list a kind that the platform turned off. When no enabled kind is left for a new machine, the dialog says so, and **Create** is disabled. **Issue certificate** under **Shared certificates** follows the kind **CertificateAndApiKey** in the same way.

**New machine** gives a machine its scopes, in two groups. **Runtime scopes** read and write single documents. **Management scopes** add bulk and structural work, on top of the runtime scope of the operation:

| Scope | Group | Opens |
| --- | --- | --- |
| `Annotation.Read` | Runtime | Reading annotations, their history and the deleted ones |
| `Annotation.Write` | Runtime | Writing annotations one at a time |
| `Configuration.Read` | Runtime | Reading configurations, schemas, templates, key values and the binding catalog |
| `Configuration.Write` | Runtime | Writing and deleting configurations and key values |
| `Secrets.Read` | Runtime | Receiving the values of secrets: in resolved configurations, revealed key values and exported key values, with `Configuration.Read` |
| `Secrets.Write` | Runtime | Writing secret key values, with `Configuration.Write` |
| `Configuration.Transfer` | Management | Exporting and importing a view, and exporting and importing key values, with the scopes of what they include (an import of a view also needs the management scopes below for its schemas, templates and annotations) |
| `Schema.Write` | Management | Writing and deleting schemas, and importing them into a view, with `Configuration.Write` |
| `Template.Write` | Management | Writing and deleting templates, and importing them into a view, with `Configuration.Write` |
| `Annotation.Manage` | Management | Creating many annotations at once, deleting them and restoring them, and importing them into a view, with `Annotation.Write` |
| `KeyValue.Manage` | Management | Protecting key values and restoring many at once, with `Configuration.Write` (protecting also needs `Secrets.Write`) |

Either read scope also lists the views of the project. By default, the two secrets scopes work for every machine. When the project [gives its secrets only to some machines](#which-machines-get-secrets), **New machine** and the machine detail say so for a machine that gets none.

**Presets** above the groups fill both of them for a typical machine. The dialog opens with **Runtime reader**, and the boxes can still be changed after a preset. The machine keeps its scopes, not the preset.

| Preset | Scopes |
| --- | --- |
| Runtime reader | `Annotation.Read`, `Configuration.Read` |
| Runtime with secrets | `Annotation.Read`, `Configuration.Read`, `Secrets.Read` |
| CI writer | `Annotation.Read`, `Annotation.Write`, `Configuration.Read`, `Configuration.Write` |
| Git sync | The scopes of CI writer, `Configuration.Transfer`, `Schema.Write`, `Template.Write` and `Annotation.Manage`: it imports every kind |
| Backup | The scopes of Runtime reader and `Configuration.Transfer` |
| Schema deployer | `Configuration.Read`, `Configuration.Write`, `Schema.Write`, `Template.Write` |

Picking a write scope also picks its read scope, and clearing a read scope clears its write scope. **Create** needs at least one runtime scope. Not everyone gives every scope:

- Only Administrators give management scopes; below Administrator the group is disabled.
- Only users with secret rights (ContributorWithSecrets or a higher role) give `Secrets.Read` and `Secrets.Write`; below that role, both are disabled.
- A preset with a scope you cannot give is disabled too.

Give management scopes only to machines that need them, such as a pipeline that syncs a view with a git repository (**Git sync**). Resetting a machine, editing its rules or deleting it needs the role its scopes need: ContributorWithSecrets for a secrets scope, Administrator for a management scope. Below that role, such a machine has no **Reset**, no **Edit rules** and no delete, as deleting it would stop whatever runs with its scopes. The machine list shows a badge per scope, outlined for runtime scopes and shaded for management scopes, and the detail lists the **Runtime scopes** and the **Management scopes** with what each opens, or **None**.

::: warning
Machines created before these scopes existed have none: the API refuses their API keys and certificates with `401` and their client credentials with `403`, and a federated machine gets no token. Their detail shows **None** in both groups. A machine's scopes cannot be edited: create a new machine with the scopes it needs, switch the service or pipeline to it, and delete the old one.
:::

**Federated machines** have no secret. A workload that already has a token of its platform (GitHub Actions, Kubernetes, Vercel, an Azure managed identity, AWS or Google Cloud) exchanges it at the project's token endpoint for a short-lived Storyteller token. Trust comes in two parts:

- **Trusted issuers** (Administrator), a section of Machines: the issuers whose tokens the project accepts, with where their keys come from (discovery, a JWKS URI or a pasted JWKS), the longest token lifetime and the claims every token must carry. **Add trusted issuer** offers a template per platform (GitHub Actions, Kubernetes, Vercel, Azure managed identity, AWS, Google Cloud, Custom) that fills the issuer, the lifetime and the required claims, and tells what to fill in, such as your GitHub organization id. Replace the `<placeholders>` of a template before you add it. The issuer cannot change once it is added; add a new trusted issuer instead. Deleting one stops its tokens within a minute, even while machines still use it, and its name stays taken until those machines' rules change. A project has at most 20 trusted issuers.
- **Federation rules** (Contributor), set with **New machine** and the **Federated** kind: per rule a trusted issuer, the audience, the subject, and further claim pins. The hints under the fields tell what each platform puts there. **Create** stays disabled until every rule is complete. Without a trusted issuer, Administrators get a link to the section, and Contributors are told to ask one. The machine detail lists the rules; **Edit rules** replaces them, and **Setup** shows the setup again.

The audience of a new rule is preset to the project's token endpoint, built from the address the UI calls the API at. **Edit rules** presets new rules with the audience the machine's other rules use, so one machine keeps one audience. Behind a proxy, or when the API has its own public base URL, the token endpoint the API names can differ from that address. The machine detail and the setup then flag each rule whose audience is not the token endpoint, except rules of an Azure issuer, whose audience is the app registration. A workload must request its platform token with exactly the rule's audience, so either use the flagged audience or change it with **Edit rules**.

The API checks issuers and rules and explains a refusal in the dialog, for example an audience that belongs to another service or a GitHub rule without an organization or repository id.

After **Create**, a federated machine shows its setup instead of credentials: the machine id (`client_id`), the token endpoint and a `curl` token exchange that names the audience to request, one per trusted issuer when the rules differ. A machine with a rule of a GitHub Actions issuer also gets a GitHub Actions step with that rule's audience. A federated machine has no **Reset**: change its rules instead. [Authentication](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/authentication.md#machine-access-with-workload-identity-federation) describes each platform's setup.

**Reset** in the machine list replaces the secret of a machine: its API key, or the client secret of a `Client credentials` machine. The current secret stops working at once, and the new one is shown once. A reset of a `Certificate and API key` machine replaces only its API key; its certificate, its own or a shared one, keeps working. A `Certificate` machine has no **Reset**, as it has no secret: the machine renews its certificate before it expires. To replace its certificate, create a new machine, switch the service to it and delete the old one.

**Project settings.** The default time zone of new annotations, the date format and the names, colors and icons of the annotation types belong to the project: the API stores them, so everyone in the project sees the same in every browser, and other clients read them from the API ([Project settings](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/access.md#project-settings)). Every member sees them on Settings, and Administrators and Owners change them:

- The cards **Annotations**, **Dates** and **Annotation types** edit one draft. **Save project settings** below them stores it for everyone and confirms with "Project settings saved". Until then the rest of the UI keeps the saved settings, and only the previews of the type editor show your changes. Leaving the page with unsaved changes asks first.
- **Use the default** sets the time zone back to `UTC` or the date format back to `yyyy-mm-dd`, and **Reset to built-in** gives every type its built-in name, color and icon again. They change the draft too, so **Save project settings** stores them.
- If someone saved the project settings after you opened them, Save stores nothing and says so. Your changes stay: **Load the new settings** replaces them with the saved ones, or a second Save stores yours over them. When the saved settings cannot be read, the page offers **Read them again** first. When the API refuses the settings, the page lists what is wrong, and your changes stay too.
- Contributors and Readers see the settings read-only, with an **Administrator** lock on each of the three cards.

Before the API stored them, these settings were kept in each browser. A browser that still has such settings for a project whose settings were never saved shows **Project settings of this browser** on Settings, with what they change. Administrators **Save for the project**, which stores them for everyone only while the project still has no saved settings, or **Discard** them; everyone else is asked to have an Administrator save them. Once the project has saved settings, a browser forgets its old ones for the project when it opens it. Your own Preferences on the account page stay in your browser, as before.

The **default time zone** is `UTC` until an Administrator picks another one. New annotations start in it, and the **New** dialog lets you pick another zone for each annotation. The list offers the IANA time zones that both your browser and the API know. A project's zone that your browser does not know yet (one newer than the browser) still shows by its name on Settings and stays when you save other changes; the **New** dialog of that browser then starts in `UTC`. The account page has no time zone of its own.

Every date in the UI has the same format: `yyyy-mm-dd` (`2026-10-13`) until an Administrator picks another one under **Date format** on Settings. The other formats are `dd.mm.yyyy`, `dd/mm/yyyy`, `mm/dd/yyyy` and `d mmm yyyy` (`13 Oct 2026`). Your own **Date format** on the account page wins over the project's, in every project. **Project default** follows each project again.

- The format applies to the dates in lists, tooltips, banners and messages. A date with a time adds the time on the 24-hour clock and the zone (`2026-10-13 15:04 UTC`).
- The date fields of annotations and configurations show their parts in the same order.
- Relative times ("3 hours ago") and the values in documents and in the API (ISO 8601) do not change.

**Annotation types** on Settings gives each of the seven types a name (and its plural), a color and an icon for the whole project: chips, the legend of the graph, lists, filters and dialogs all use them. Your own **Annotation types** on the account page win over the project's, in every project, field by field. A field you leave empty uses the project's value, and then the built-in one.

- The colors come from a palette that keeps WCAG AA contrast in both themes, and the icons from a fixed set.
- Only the way a type is shown changes. Keys keep their codes (`exe`), and the API, the documents and the filter (`type:exe`, `type:execution`) keep the type names. The type chips on **Schemas** keep showing the codes.

New credentials (API keys, certificates with their password, client secrets) are shown **once**. The dialog stays open until you confirm that you stored them. Copies to the clipboard are announced, and the UI never keeps the credentials. Federated machines have no credentials, so their setup dialog closes like any other and can be opened again from the machine detail.

### Which machines get secrets

**Only these machines get secrets**, a group in the **Secrets** section of Settings (Administrator), has two boxes: **Machines with a certificate** and **Federated machines**. Nothing is ticked at first, so every machine with a secrets scope gets the secrets of the project. With a box ticked, only machines of that kind read and write them; people are never affected. A box can be ticked only when the project enables a kind of machine for it under Machine authentication and the platform offers that kind; otherwise it is disabled and says why, or is not there when the platform leaves out what it doesn't offer. Saving asks first when more kinds of machines would get the secrets, and when machines would lose them.

Turning off the last kind of machine of a ticked box under Machine authentication never opens the secrets to other machines by itself. Saving asks what you want. When no other box is ticked: **Open secrets to every machine**, **Keep them closed** or **Cancel**. When the other box stays ticked: **Untick the box**, **Keep it ticked** or **Cancel**; nothing opens to other machines then. While a box stays ticked without a kind, no machine gets the secrets through that box, and the Secrets section shows a warning.

### Which levels secrets can have

**Allowed levels**, in the **Secrets** section of Settings (Administrator), turns on the levels that the secrets of the project can have. **HSM**, **BYOK** and **HYOK** can't be turned on when the platform doesn't offer them, or when [the plan of the organization](#the-type-and-the-plan-of-an-organization) doesn't include them, and the text below each level says why. A platform that leaves out what it doesn't offer doesn't list such a level, unless the project allows it. When the project allows such a level already, you can only turn it off, once no secret has it: after you save, you can't turn it on again. What counts for its secrets until then:

| Level | Secrets that have it | New secrets, and secrets of another level |
| --- | --- | --- |
| Not in the plan | They work as before. You can reveal them and set new values. | They can't get it. |
| Not offered | They are kept, but nobody can read or write them now. You can set a new value with another level. | They can't get it. |

Wherever you choose a level in the **Values store**, such a level is disabled and says why. A secret that has a level outside the plan keeps it when you set a new value. An import also lets you pick such a level, because a secret of the file may have it already: **Check** and **Import** name the keys that the platform refuses, with the reason, and nothing is written then. The BYOK key and the HYOK recipients of the project stay on Settings, with a note that no new secret can use them.

## Version and what's new

On the hosted platform, the lower left corner of the sidebar shows the version of the app, such as `v0.1.0`; in the collapsed sidebar it is an icon. Click it to see what is new in that version, the day it was released and its build, with a link to the [release notes](release-notes) of every version. **What's new** in the command palette and in the menu of your account opens the same summary, also on a phone. An environment other than production shows its name there instead, such as `local`.

The app keeps running the version it loaded, so a tab that stays open learns when a newer version is released: a message says so, and **Reload** in the message, at the bottom of the sidebar or in the command palette loads it. If you have unsaved changes, the browser asks first. A page that the open tab had not loaded yet can be gone after a release; the app then opens that page from the newer version instead of failing.

## Deleting projects, organizations and views

An Owner deletes a project or an organization, and an Administrator deletes a view of a project. What you delete is gone for everyone at once: from the switchers, the overview, **Organizations** and the lists of views. It stays restorable until its purge starts, 14 days after the delete unless the deployment sets another window. Then the platform removes it in the background, for good: its annotations, configurations, templates, schemas, values and secrets, and for a project or an organization also its machines, invitations and the memberships of its members. The [access audit](#people-machines-and-settings) of the organization keeps the records of the deletion. The rules are in [Access points](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/access.md#deletion).

**The deletion dialog.** Every delete asks the same way. It first counts what goes: the views, annotations, configurations, values, secrets, machines, members and pending invitations, and for an organization it lists every project in it, members or not. Then you type the name, the project's key such as `acme.billing`, the organization's name or the view's name, in **Type … to confirm**; the delete button stays off until it matches, and **Cancel** sends nothing. The dialog opens only after a recent sign-in (see [Signing in again to confirm](#signing-in-again-to-confirm)), so a new sign-in never loses a typed name. A refusal stays in the dialog and says what to do: a name that does not match, the deployment's exhibition (which cannot be deleted), the view `default`, a purge that has started, or a role that is too low.

**Delete project** is in the **Danger zone** at the end of the project's **Settings** (`#danger-zone`), for the Owners of the project and of its organization. After the delete the UI opens the organization's overview (or **Organizations**, when you have no role in the organization itself) and forgets what your browser kept of the project (its settings and its catalog). The toast "Project acme.billing deleted" says until when it can be restored, in the organization's settings for an Owner of the organization and on **Organizations** for an Owner of the project only (under **Recently deleted projects**, since the organization's settings are for its Owners), and offers **Undo**, which restores it.

**Delete organization** is in the **Danger zone** of **Organization settings**, for its Owners: the organization and every project in it. Its toast offers **Undo** too. A deleted organization has no pages of its own, so its Owners restore it under **Recently deleted organizations** on **Organizations**, or on the page its address shows (below).

**Recently deleted**, on **Organization settings**, lists the deleted projects of the organization, who deleted them and when, and the day their purge starts:

- **Restore** brings the project back with everything in it, while its purge has not started.
- **Delete now** starts the purge at once, after you type the name again. It runs within a few minutes and cannot be undone.
- Once the purge has started, the row says so ("The purge has started."), without **Restore**; "purge failed" means that it is tried again.

**Views.** On **Views**, Administrators have **Delete** on every row but `default`, which is never deleted. **Show deleted** lists the deleted views until their purge ends, with **Restore** while the view can be restored and **Delete now** while its purge has not started (or failed and is tried again); a row whose purge was asked for, has started or failed says so. Readers and Contributors see neither. After a delete, the switcher and every other list of views forget the view, a remembered place in it goes back to `default`, and the toast offers **Undo**.

**The page of a deleted target.** A link or a bookmark into a deleted project, organization or view shows **Deleted**: "The project acme.billing was deleted", by whom and on which day, and until when it can be restored, or the day it was purged. A page that is open when its target is deleted turns into it at its next request. Those who may restore the target get **Restore**, which opens the page again, and **Delete now**; everyone else reads who can restore it (an Owner of the project or of its organization; for a view, an Administrator of the project). The page links **Your organizations**, and for a view **Views of the project**.

## Keyboard

| Keys | Action |
| --- | --- |
| `Ctrl K` / `⌘ K` | Command palette |
| `/` | Focus the filter |
| `[` | Collapse or expand the sidebar |
| `G` then `A`, `C`, `G`, `T`, `S`, `E`, `O` | Annotations, Configurations, Graph, the Templates, Schemas and Export & Import tabs of Modeling, Organizations |
| `J` / `K`, `Enter`, `Esc` | Next / previous row, open, close the detail |
| `Ctrl S` / `⌘ S` | Save |
| `?` | All shortcuts |

## Phones, themes and accessibility

The UI adapts to the screen:

- **Phone:** the lists become cards, the detail opens full-screen, and the filters move to a bottom sheet.
- **Tablet:** the detail slides in from the right, or opens in full screen.
- **Desktop:** the resizable sidebar sits beside the list; the detail opens over the list, pinned beside it and resizable, or in full screen. In a window from 1024 to 1279 px wide the sidebar starts collapsed to its icons, and widening the window expands it. If you collapse it in a wider window, it stays collapsed when you reload.

It follows the system light or dark theme unless you pick one in the command palette or on the account page. The account page also keeps your other preferences: row density, editor formats, the date format and your own names, colors and icons of the annotation types.

Buttons, links, the selected item and the focus use the purple of the 42 logo: a deeper shade in the light theme and a lighter one in the dark theme, so text in it keeps WCAG AA contrast in both.

Accessibility:
- The screens are tested against WCAG 2.1 AA (axe), in the light and the dark theme.
- Types and statuses always carry an icon and text, not only a color. That holds for renamed and recolored types too.
- Reduced motion turns off the graph animation and panel transitions.

## Running it

The application lives in `src/Platform/ui.admin`. For local development:

- `npm run dev:mock` serves it on port 5174 with an in-browser mock API and a fake user. Use `?mock-scenario=large` for a view of 16,000 annotations.
- `dotnet run --project src/Platform/Aspire.Host/src` starts it next to the API, on port 5173.

An environment can also turn on error reporting (Sentry) and usage analytics (PostHog). Both know you only by your user id, never by your e-mail or name, and see a page as its template, such as `/:org/:project/:view/key-values/:key`, without the query: sign-in codes, invitation tokens and filter text stay in the browser. Analytics counts pages and clicks on links and buttons, with their text, such as the name of the organization, project or key you clicked, but nothing inside the dialogs and screens that show secrets, documents or people; it sets no cookie and honours Do Not Track. Error reports list the API calls before the error, whose paths name the organization, project, view and key, but never contain the body of an API response. The mock mode sends nothing.

Deployments are static (Azure Static Web Apps). Each environment provides an `app-config.json` with the API address and the AuthKit domain. See the [README](https://github.com/akobr/mono.me/tree/main/src/Platform/ui.admin) for setup, configuration and the WorkOS checklist.

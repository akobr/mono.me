# Release notes

What is new in each version of the [admin UI](admin-ui), the browser application of the 2S Platform at [app.2s.42for.net](https://app.2s.42for.net). The newest version comes first.

The app shows its version in the lower left corner, at the bottom of the sidebar. Click it, or pick **What's new** in the command palette or in the menu of your account, to see what is new in that version. When a newer version is released while the app is open, it tells you, and **Reload** brings it.

## 0.1.0 {#v0-1-0}

*1 December 2026.* The admin UI of the early access, and the first version with release notes. Everything you need to run a project on the 2S Platform, from your first sign-in on.

**Version and what's new**

- The version of the app sits in the lower left corner and opens a summary of what is new in it, with a link to this page.
- A tab that stays open learns about a newer version: a notice and a **Reload** button at the bottom of the sidebar bring it. A page of an older version that is gone loads the newer version instead of failing.

**Getting started**

- Onboarding in five steps: what the platform is, where your data lives, how it is secured, the exhibition, and your first organization and project.
- The [exhibition](live-demo), a read-only demo project that you can join during onboarding or later on Organizations, and leave on its Settings.
- Invitations to organizations and projects, which the invited person accepts when they sign in.

**The catalog**

- Annotations as a grid, a tree with every path, and a graph, with a filter language, saved state per view and keyboard navigation.
- The history of every annotation, its relations, soft delete with undo, restore, and permanent delete.
- Bulk creation from a list of keys, with their missing ancestors.

**Configuration and modeling**

- Configurations with the own and the effective document, the composition that shows where every value comes from, bindings, versions, differences and restore.
- Modeling: templates per annotation type and JSON schemas, read-only for Readers.
- Compare the effective configuration of a key in two views, and compare and copy a selection of annotations and configurations to another view.
- Export and import of a view as a zip, also as a git repository with every version as a commit.

**Values, people and machines**

- The values store: key/value pairs and secrets on five protection levels, the project's policy for secrets, and Monitor with the usage and the audit trail of the values.
- Members and invitations, machines with API keys, certificates and federated tokens, trusted issuers and shared certificates.
- Project settings: names, colors and icons of the annotation types, a default time zone and a date format.
- The access audit of an organization, for its Owners and Administrators.

**Added since**

- An organization is personal or commercial. You choose when you create it. An account has one personal organization, and its Owner can make it a commercial one later.
- The page of an organization shows its type and, where not every organization can use everything, its plan and what it can use.
- A kind of machine or a protection level that you can't use is disabled and says why: the platform doesn't offer it, or the plan of the organization doesn't include it.
- The settings of a project show only the kinds of machines and the protection levels that the hosted platform offers, unless the project uses another one already.

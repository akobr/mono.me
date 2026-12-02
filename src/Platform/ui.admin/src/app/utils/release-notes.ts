// The short release notes of the admin UI: only what is new in the version of this build, for the dialog that the
// version in the footer opens (424-367). The notes of every version are on 42for.net. Releasing a version raises the
// version of package.json, replaces latestRelease and adds its section to docs/42for.net/platform/release-notes.md;
// test/unit/utils/release-notes.test.ts keeps the three together.
//
// A highlight may show a picture: put it in app/assets/release-notes/ (<version>-<name>.png, about 960 px wide), import
// it here and give it a text alternative. Vite bundles it with a hashed name, so the picture belongs to its build, and
// never inlines it (vite.config.ts): the dialog opens it at full size, which a data: URL cannot.

/** A highlight with a picture under its sentence. */
export interface ReleaseHighlightWithImage {
  text: string
  /** The address of the picture: an import of app/assets/release-notes/. */
  image: string
  /** What the picture shows, for those who cannot see it. */
  alt: string
}

export type ReleaseHighlight = string | ReleaseHighlightWithImage

export interface ReleaseNotes {
  /** The version, equal to the version of package.json. */
  version: string
  /** The day of the release, yyyy-mm-dd. */
  date: string
  /** One or two sentences. */
  summary: string
  /** What is new, one sentence each, at most six; a highlight may have a picture. */
  highlights: ReleaseHighlight[]
}

/** What is new in the version of this build. */
export const latestRelease: ReleaseNotes = {
  version: '0.1.0',
  date: '2026-12-01',
  summary:
    'The admin UI of the early access, and the first version with release notes. Everything you need to run a project on the 2S Platform, from your first sign-in on.',
  highlights: [
    'The version of the app now sits in the lower left corner. It opens these notes, and the app tells you when a newer version is ready.',
    'Onboarding takes you to your first organization and project, and to the exhibition, a read-only demo project you can join and leave at any time.',
    'Annotations as a grid, a tree and a graph, with their history, the deleted ones and bulk creation.',
    'Configurations with their composition, templates and schemas, versions, and the comparison and copy between views.',
    'Export and import of a view, also as a git repository, and the values store with its secrets.',
    'Members, invitations, machines, project settings, and the access audit of an organization.',
  ],
}

/** A highlight as a sentence and an optional picture. */
export const highlightParts = (highlight: ReleaseHighlight): { text: string; image?: string; alt?: string } =>
  typeof highlight === 'string' ? { text: highlight } : highlight

/** The release notes of every version, on 42for.net. */
export const releaseNotesUrl = 'https://42for.net/platform/release-notes'

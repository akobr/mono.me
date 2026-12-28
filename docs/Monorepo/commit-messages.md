# Commit messages (conventional)

`mrepo` reads the commit messages to calculate the next version, to write the release notes and to decide which builds start. It never checks or refuses a message. A message that it does not understand is only an [unknown change](#unknown-changes) in the release.

## The format

The first line follows the [conventional commits](https://www.conventionalcommits.org):

```text
<type>(<scope>)!: <description>
```

```text
feat(api): list the open orders
fix: show the price with the tax
feat(api)!: rename the property price to total
```

- The **type** decides how the version grows, see [types](#types). Write it in lower case.
- The **scope** is optional, and you can write anything there: `fix(ui.admin): …`, `feat(api, cli): …`. It only helps the reader. Which item a commit belongs to is decided by [the changed files](#which-commits-count-for-an-item).
- **`!`** marks a [breaking change](#breaking-changes).
- The **description** goes to the release notes as it is. Write it for the people who will read them.
- **Leave an empty line after the first line.** Without it, the next lines are a part of the description.

The first line has to start with the type. With anything before it, such as an emoji or a number of an issue, the message is an unknown change.

## Types

| Type | Change | Version `1.0.3` becomes | In the release notes |
| -- | -- | -- | -- |
| `feat` | minor | `1.1.0` | New features |
| `fix`, `perf`, `refactor` | patch | `1.0.4` | Minor changes |
| `style`, `test`, `build`, `ci`, `docs`, `chore` | harmless | stays | no |
| any type with a breaking change | major | `2.0.0` | Breaking changes, and in the section of the type |
| `release` | none | | no, it is the commit that `mrepo release` creates |

The tool has no types of its own. The table shows the usual setting of `release/changes` in [mrepo.json](mrepo-json.md#release), and you can add other types. Only `feat` is listed under `New features`. Any other type from the list `minor` is under `Minor changes`.

> A repository created by `mrepo new repository` does not have `chore` in the list. Add it to `harmless`.

## Breaking changes

Mark a breaking change with `!` after the type or the scope, or with the text `BREAKING CHANGE` in the message:

```text
feat(api): rename the property price to total

BREAKING CHANGE: clients have to read total instead of price
```

- Only the first line gets to the release notes, so say there what has changed. The text after `BREAKING CHANGE` is not in them.
- The text has to be exactly `BREAKING CHANGE`, in upper case. It counts anywhere in the message, also in the sentence "this is no BREAKING CHANGE".
- A breaking change with a type that is not in `mrepo.json` is only an unknown change.

## Which commits count for an item

An item is the repository, a workstead or a project, see [structure](structure.md#how-the-tool-sees-the-folders). A commit belongs to it when it changes any file in its folder: code, tests, `version.json`, everything. One commit can belong to several items.

- The documentation in `docs` and the files in the root, such as `Directory.Packages.props`, do not belong to any item. For a release of the whole repository only `src` counts.
- Dependencies are not followed. A change in a library is not a change of the projects that use it.
- When a folder is renamed, the history of the item starts with the commit that renamed it.

Keep changes of independent items in separate commits. Otherwise the same description is in the release notes of each of them.

## Links to issues

An id of an issue anywhere in the message becomes a link in the release notes, when [`issueUrlTemplate`](mrepo-json.md#release) is set:

```text
fix: show the price with the tax

Refs: #12, ABC-34
```

- An id is `#` or letters in upper case with a dash, and then numbers or lower-case letters: `#12`, `ABC-34`. Words that look the same become links too, such as `UTF-8` or `API-key`.
- **Do not start the description with an id or such a word.** It is removed from the text, also without `issueUrlTemplate`: `fix: #12 show the price` is `show the price`, and `feat: API-key for the shop` is `for the shop`. Put the id at the end of the message.
- An address in the message, such as `https://example.com/spec`, is always added as a link.

## Unknown changes

These commits are unknown changes:

- a message without a type, such as `Update readme`,
- a type that is not in `mrepo.json`, also a typo, or `Feat` instead of `feat`,
- a merge commit, such as `Merge pull request #12 from …`,
- a revert, such as `Revert "feat: list the open orders"`. The reverted commit still counts, so correct the release notes by hand,
- an emoji code, such as `:sparkles: list the open orders`. The codes that `mrepo new repository` writes to `mrepo.json` have no effect.

They do not change the version, but they are listed in the release notes with their id. `mrepo release` shows them before the release, and warns about them as `danger changes`, because any of them can be an important change that nobody sees.

## Merging

- **Rebase and merge** keeps every commit with its message. The release notes have one line for each of them.
- **Squash and merge** makes one commit from the pull request, with its title as the message. The title has to follow the format. The number that GitHub adds, `feat: list the open orders (#12)`, is fine here. Remove it only for [a release commit](releasing.md#2-merge-the-release-commit).
- **A merge commit** adds an unknown change to the commits of the branch. It can be listed for other items too, when they have changed since the branch was started.

## Trailers

A line at the end of the message can ask for a build, although no file changed:

```text
ci: deploy the shop again after the outage

Mrepo-Trigger: deploy src/Shop/Web
```

See [triggers](triggers.md#start-something-without-a-change).

## Check the messages

`mrepo` does not check the messages, so a typo is found only at the next release. [CommitLint](https://commitlint.js.org/) with [Husky](https://typicode.github.io/husky/) checks each message when you commit. `mrepo new repository` prints the commands for the installation, but it does not install anything.

The commit of a release has the type `release`, which is not in the usual rules of CommitLint. Add it to the allowed types in the configuration of CommitLint.

# Final version after a prerelease

Issue [424-576](https://linear.app/424fun/issue/424-576). Paths are relative to `src/Monorepo/Cli/`.

## Problem

After a prerelease such as `2.0.0-beta.1`, `mrepo release` never offers the final version `2.0.0`:

| Last tag | Changes since then | Offered |
|---|---|---|
| `v.2.0.0-beta.1` | fix | `2.0.1-beta.1` |
| `v.2.0.0-beta.1` | feature | `2.1.0` |
| `v.2.0.0-beta.1` | breaking change | `3.0.0` |
| `v.2.0.0-beta.1` | only harmless or unknown | asks, then `2.0.1-beta.1` |
| `v.2.0.0-beta.1` | none | stops with `No changes has been detected`, exit code 40 |

The last row is the usual end of a beta: nothing has changed, and the beta becomes the final version. This needs an extra commit in the folder of the item today, for the root even a change in `src`.

The release notes of the final version have only the changes since the last beta. With nothing changed they are empty.

## Current State

`src/Commands/Release/ReleaseCommand.cs`:

| Lines | What happens |
|---|---|
| 116-117 | Reads the releases from the git tags. `releases[0]` has the highest version. |
| 139 | Collects the changes. The walk stops at **every** release, also at a prerelease. |
| 141-146 | Without a change the command stops. |
| 148-150 | `previousVersion` is the version of the last release. |
| 160-178 | Sorts the changes into major, minor, patch and harmless. |
| 186-219 | Offers the next major, minor or patch version of `previousVersion`. |
| 234-238 | The preview takes these changes. The change list and the notes are made from them. |

`GetNextMajor`, `GetNextMinor` and `GetNextPatch` in `src/Extensions/SemVersionExtensions.cs` count the numbers up. They do not know that `2.0.0` comes after `2.0.0-beta.1`. `GetNextPatch` keeps the prerelease on purpose since 424-502, because nothing better was known for this case.

[424-564](https://linear.app/424fun/issue/424-564) has a plan for a `version.json` that is **ahead** of the last tag, for example when the file says `2.0.0` after `v.2.0.0-beta.1`. It leaves the usual case as it is: after the release of a beta, the file has the version of this beta.

## Proposed Changes

### 1. The rule

It is used only when the last release is a prerelease. After a stable release nothing changes.

1. **The final version** is the last release without its prerelease: `2.0.0` for `2.0.0-beta.1`.
2. **It is offered when it is high enough** for all changes since the last **stable** release:

   | Greatest change since the last stable release | The final version must have at least |
   |---|---|
   | Breaking change | the next major version |
   | Breaking change, and the last stable release is 0.x | the next minor version |
   | Feature | the next minor version |
   | Fix, or nothing important | nothing more |
   | There is no stable release | nothing more |

3. **Otherwise the next version after the last stable release is offered**, as if there was no prerelease.
4. **Without a change since the last release** the command goes on, because the final version is a new release.
5. **There is no question before the preview.** `Do you want to proceed with the release` asks if a release makes sense without an important change. After a prerelease it does.

| Earlier releases | Changes since the last one | Offered |
|---|---|---|
| 2.0.0-beta.1 | none, docs, fix, feature or breaking | `2.0.0` |
| 1.0.3, 2.0.0-beta.1 | none, docs, fix, feature or breaking | `2.0.0` |
| 1.0.3, 1.1.0-beta.1 | fix or feature | `1.1.0` |
| 1.0.3, 1.1.0-beta.1 | breaking | `2.0.0` |
| 1.0.3, 1.0.4-beta.1 | feature | `1.1.0` |
| 0.9.0, 0.10.0-beta.1 | breaking | `0.10.0` |
| 0.9.0, 0.9.1-beta.1 | breaking | `1.0.0` |

**Why since the last stable release:** a breaking change that is already in `1.1.0-beta.2` is new for everybody who has 1.0.3. The changes since the beta alone would hide it. The plan of 424-564 measures it in the same way, so both can use one rule later.

**Why 0.x is different:** SemVer allows a breaking change there without a new major version. Nobody gets `0.10.0-beta.1` by accident, because the tool never offers the first beta. So the number was chosen, and `1.0.0` would be a surprise.

**The next beta is not offered.** The tool cannot know if a beta is the last one. The issue asks for the final version, and `change version` is there for another beta. A message says so.

### 2. The changes of the release

The change list and the notes depend on the version:

- **A final version** has all changes since the last stable release. Its version is calculated from them, and the users of the stable version have seen none of them.
- **A prerelease** has the changes since the last release, as today.

It is decided by the version in the preview. When you change it from `2.0.0` to `2.0.0-beta.2` and back, the change list follows.

### 3. Code

- **`src/Commands/Release/ReleaseChange.cs`** (new): the enum `None`, `Patch`, `Minor`, `Major`. The plan of 424-564 has the same one.
- **`src/Commands/Release/ReleaseChanges.cs`** (new): the changes of a `GitHistoryReport`, sorted by `ReleaseChangesOptions`, with `Greatest` and `IsEmpty`. It replaces the four lists in `ReleaseCommand`, because the changes are needed twice now.
- **`src/Extensions/SemVersionExtensions.cs`**: `GetNext(ReleaseChange)`, and `GetNextStable(SemVersion? lastStable, ReleaseChange change)` with the rule of part 1. Both are pure, so a table can test them.
- **`src/Commands/Release/ReleasePreview.cs`**: `ChangesSinceLastRelease` and `ChangesSinceStableRelease` instead of the five lists. `Changes` returns the right one for the version.
- **`src/Commands/Release/ReleaseCommand.cs`**: a second call of `GetHistory`, only after a prerelease, which stops only at the stable releases. The choice `show unknown changes` is there when the current list has such changes.
- **`src/Commands/Release/ReleaseHelper.cs`**: reads the changes from `preview.Changes`.

`GetNextPatch` stays as it is, because `mrepo update version` uses it.

### 4. Say why

One message before the preview:

| Case | Message |
|---|---|
| The final version is high enough | `The last release 2.0.0-beta.1 is a prerelease, so its final version 2.0.0 is offered. It has all changes since 1.0.3.` |
| There is no stable release | `The last release 2.0.0-beta.1 is a prerelease, so its final version 2.0.0 is offered. It has all changes since the beginning.` |
| It is not high enough | `The last release 1.1.0-beta.1 is a prerelease, but the changes since 1.0.3 need a higher version than 1.1.0.` |

Then, in all cases: `Pick 'change version' to release another prerelease.`

### 5. Tests

- **`test/Extensions/SemVersionExtensionsTests.cs`**: the rule as a table.
- **`test/Commands/VersionCommandTests.cs`**: the two rows of `Release_TheNextOne` with a prerelease now give the final version. New: a final version without a new commit, with a harmless one, for the root and for a workstead; the notes with the changes of two betas; a breaking change in a beta; another beta by `change version` with only its own changes; two parts in the file.
- A run of the built tool in a terminal: beta, second beta, final version, tag, next fix.

### 6. Documentation

- **`docs/Monorepo/releasing.md`**: "Prerelease versions" describes the new behaviour, the way around it goes away. Also the message `No changes has been detected`, and the limit about old versions.
- **`docs/Monorepo/versioning.md`**: the table with the next versions, because `mrepo release` and `mrepo update version` differ after a prerelease.

## Not part of this plan

- **The next number of a prerelease**, `2.0.0-beta.2`, as an own offer.
- **A `version.json` that is ahead** of the last tag (424-564).
- **What `mrepo update version` offers.** It reads only the file and knows no releases.
- **A lower prerelease below a stable release.** After `1.1.0` the walk still stops at the tag `v.1.1.0-beta.1` too.

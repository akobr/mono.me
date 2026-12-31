# sform without .NET

The scripts that build `sform` for a machine without .NET: one executable per system, the archives of a GitHub release with their checksums, and the npm package `@42for.net/sform`. Node 22 or newer, no dependencies, so there is nothing to install before them. How people install and use the result is in the [documentation of sform](../../../../docs/42for.net/cli/sform.md).

| System | Archive | npm package |
|---|---|---|
| Windows x64, arm64 | `sform-<version>-win-x64.zip`, `-win-arm64.zip` | `@42for.net/sform-win32-x64`, `-win32-arm64` |
| Linux x64, arm64 (glibc) | `sform-<version>-linux-x64.tar.gz`, `-linux-arm64.tar.gz` | `@42for.net/sform-linux-x64`, `-linux-arm64` |
| macOS x64, arm64 | `sform-<version>-osx-x64.tar.gz`, `-osx-arm64.tar.gz` | `@42for.net/sform-darwin-x64`, `-darwin-arm64` |

An archive holds `sform`, `app.config.json`, `LICENSE`, and the notices of what is inside the executable: `THIRD-PARTY-NOTICES.md` of the code in this repository, `THIRD-PARTY-PACKAGES.txt` of the NuGet packages (`src/notices.mjs` writes it, and stops the build at a license that nobody has read yet), and in `dotnet/` those of the .NET runtime. The executable is the CLI project published with `-p:SformStandalone=true` (`../src/Cli.csproj`): self-contained, one file, compiled ahead of time for a quick start, not trimmed.

It differs from the dotnet tool in two things:

- **`app.config.json` names the hosted platform** (`https://api.2s.42for.net/api`) and no sign-in, which the platform names itself (`src/release-config.mjs`).
- **Logs and caches are in the user's `.42for.net` folder**, as the folder of the executable may be one that nobody may write to.

## Scripts

Everything goes to `.artifacts/sform-standalone/`, which git ignores.

```bash
npm test                                  # the scripts and the launcher, no build needed
node src/build.mjs                        # the build of this machine, and its archive
node src/smoke.mjs --version <version>    # runs it against a stand-in API
node src/checksums.mjs                    # SHA256SUMS over the archives
node src/npm.mjs --version <version>      # the npm packages out of the archives, on Linux or macOS
```

- `src/build.mjs --rid <runtime id>` builds for another system too (on Linux and macOS, `zip` packs the build for Windows), but an archive for Linux or macOS made on Windows has no execute bit. The release builds each one on its own system.
- `src/npm.mjs --partial` packs the builds at hand, to try the launcher.
- `src/smoke.mjs --command <file>` takes another executable, or the `sform.js` of an installed npm package. On a Linux without OpenSSL, such as `node:24-bookworm-slim`, it also checks that `sform` runs, and asks for OpenSSL where it needs HTTPS.

`@42for.net/sform` (`src/launcher/`) is one plain JavaScript file without an install script. The six packages of the builds are its optional dependencies, in exactly its version, and npm installs the one whose `os`, `cpu` and `libc` fit. The launcher starts it with its own streams, passes signals on, and ends with its exit code.

## Release

By hand with the workflow [`Platform.Cli-release`](../../../../.github/workflows/Platform.Cli-release.yml). Without `publish` it is a dry run: it builds and tests everything, and keeps the archives and the npm packages as the artifact `sform-release`. With `publish`, from `main` only, it publishes to npm and creates the GitHub release `Platform/Cli/v.<version>`.

Before the first release, the owner of the repository:

1. Releases the dotnet tool (424-330), so that all three ways to install `sform` start with one version.
2. Creates the environment `prod.42.Platform.Cli` in the settings of the repository, limited to `main`.
3. Creates a granular access token on npm that may write packages of the scope `@42for.net`, with **Bypass two-factor authentication** turned on, and stores it as the secret `NPM_TOKEN` of that environment. npm plans to [end publishing with such tokens](https://blog.github.com/changelog/2026-12-14-npm-ending-bypass-2fa-direct-publishing-feb-28-2027-whats-next-ga/) on February 28, 2027. After that, the job has to stage the first version of each package (`npm stage publish`) for a maintainer to approve, or somebody publishes the files of the artifact `sform-release` by hand.
4. Runs the workflow without `publish`, then with it.

The first release needs the token, as npm takes a [trusted publisher](https://docs.npmjs.com/trusted-publishers) only for a package that exists. Right before the next release, name the workflow and its environment as the trusted publisher of all seven packages, and allow `npm publish` for each: npm drops a new one that has not published within two days, and allows it only `npm stage publish` otherwise. Take `NPM_TOKEN` out of the job `publish-npm` (it stops without one today); it has the permission `id-token: write` already. Delete the token when that release is out.

When a release fails half-way, run its failed jobs again: they publish the files that the run has built, and skip the packages that npm has already. GitHub allows it for 30 days. A new run would build other files, so it stops at a version that npm has; after the 30 days only a new version helps.

The executables are not signed: Windows shows SmartScreen's warning for a downloaded file, and macOS keeps one from a browser in quarantine. Signing needs a certificate for Windows and an Apple Developer account, which the project does not have.

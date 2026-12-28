# Dependency management

The versions of all NuGet packages are in one place, the file `Directory.Packages.props`. A project only says which package it needs. This is the [Central Package Management](https://learn.microsoft.com/en-us/nuget/consume-packages/central-package-management) of NuGet, a normal part of the .NET SDK. `mrepo` adds commands which change and show the versions.

[Why centralized dependencies](why-centralized-dependencies.md) explains the reasons.

## How it works

The version, in `Directory.Packages.props` in the root:

```xml
<PackageVersion Include="Serilog" Version="4.2.0" />
```

The use, in a project file, without a version:

```xml
<PackageReference Include="Serilog" />
```

The property that switches it on, in the root `Directory.Build.props`:

```xml
<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
```

`mrepo new repository` prepares both files. In an existing repository, create them by hand and then move the versions with [`mrepo fix packages`](#move-versions-out-of-the-projects).

Keep the packages in alphabetical order, in one list without groups. New lines then get to different places, and two branches rarely have a conflict. The file from `mrepo new repository` starts with a few groups. Put its lines into one sorted list and remove the comments, because `mrepo new package` looks only at the alphabet, not at the groups.

## Add a package

```bash
cd src/Shop/Api
dotnet add src package Serilog
```

`dotnet add package` writes both parts: the reference into the project, and the version into the nearest `Directory.Packages.props`. It fails in [one case](#versions-for-a-part-of-the-repository).

`mrepo new package` writes only the version. Use it when you want to prepare a version for several projects:

```bash
mrepo new package Serilog 4.2.0
mrepo new package Serilog          # pick from the versions on nuget.org
```

## Update a package

```bash
mrepo update package Serilog 4.3.0
mrepo update package Serilog       # pick from the versions on nuget.org
mrepo update package               # pick the package first
```

Every project gets the new version, so build and test all of them. A change of `Directory.Packages.props` also affects every item below it in the [triggers](triggers.md).

> **Look at the change with `git diff` after each command.** `new package`, `update package` and `fix packages` search for the id as a part of a line and change the first line that has it. For example, `Serilog` can change the version of `Serilog.Sinks.Console`, when that line comes first. The commands do not print what they have changed.

- **Write the id with the same letter case as in the file.** For the tool `serilog` is not `Serilog`, and `new package` adds a second line.
- When `update package` with an id shows a list of packages, it did not find the id. Stop it with Ctrl+C, because your version would be written to the package that you pick.
- `new package` and `update package` ask nuget.org, also when you give the version, so they do not work offline. They do not use the feeds from `nuget.config`, so for a package from a private feed always give the version.
- The version has two or three numbers and can have a prerelease, such as `4.2.0-beta.1`. Edit the file by hand for anything else, such as `10.35.0.4138` or the range `[7.2.2]`.
- `--prerelease` adds the prerelease versions to the list.
- Do not use the option `--move` of `update package`. It can remove the package from its file and then crash.

## Versions for a part of the repository

A workstead or a project can have its own `Directory.Packages.props`, for packages that nobody else uses or for a different version. `mrepo new workstead` offers to create it:

```xml
<Project>
  <!-- Don't remove, creates a hierarchical linking -->
  <Import Project="$([MSBuild]::GetPathOfFileAbove('Directory.Packages.props', '$(MSBuildThisFileDirectory)..\'))" />

  <ItemGroup>
    <!-- only for this workstead -->
    <PackageVersion Include="Polly" Version="8.5.0" />
    <!-- another version than in the root -->
    <PackageVersion Update="Serilog" Version="3.1.1" />
  </ItemGroup>
</Project>
```

- **The import is necessary.** NuGet reads only the nearest file, so without the import the packages of the root are missing.
- **Use `Update` for a package that the root already has.** A second `Include` gives the warning `NU1506`, and the version from the root is used.
- **`dotnet add package` fails for a package that the root already has**, with the error `defined in incorrect location`. Write the reference into the project file by hand: `<PackageReference Include="Serilog" />`.
- The commands of `mrepo` work from the current folder. A new package is added to the nearest file. When a file on the way to the root already has the package, its version is changed there, also in the root.

For one project, there is a simpler way in the project file:

```xml
<PackageReference Include="Serilog" VersionOverride="4.3.0" />
```

Every exception like this makes the next update harder. Write down why it exists.

## Move versions out of the projects

```bash
mrepo fix packages
```

It removes the `Version` from the `PackageReference` lines of all projects at and below the current folder, and moves it to `Directory.Packages.props`. It is useful when you move an existing project into the repository.

- **The version from the project wins**, also over a newer one that is already in the central file. When several projects have different versions, the last one wins. Check the result with `git diff`, also for packages with a similar id.
- Run it in the workstead that has its own `Directory.Packages.props`, not above it.
- **It leaves some versions in the projects**: in test projects, ranges such as `[7.2.2]`, versions in properties, and versions in a `<Version>` element. Move these by hand, otherwise the build fails with `NU1008`.

## See what is used

| Command | Shows |
| -- | -- |
| `mrepo show packages` | The packages and versions for the current folder. In a project, `>` marks the ones that it uses |
| `mrepo info` | In a project, its packages with versions and its references to other projects |
| `mrepo show usages` | Which projects reference the current project |
| `mrepo show usages --search C:/work/other` | Which files in another folder use the package made from the current project. A relative path starts in the current folder |
| `mrepo show dependency-tree` | The references between projects, below the current folder |

The tool reads the files itself, it does not ask NuGet. That is why it does not show packages that come with other packages, and it ignores `Update`, `VersionOverride` and conditions. Packages with a range or with four numbers in the version, such as `SonarAnalyzer.CSharp`, are missing in the list. A package shown with the version `1.0.0` can also mean that the tool did not find its version. The exact answer has the .NET SDK:

```bash
dotnet list src/Shop/Api/src package --include-transitive
```

## Errors of NuGet

| Error | Reason |
| -- | -- |
| `NU1008` | A `PackageReference` has a `Version`. Move it to the central file by hand, or with [`mrepo fix packages`](#move-versions-out-of-the-projects), which leaves some cases to you |
| `NU1010` | No `Directory.Packages.props` has the version of the package. Add it with `mrepo new package`. In a nested file, check the import |
| `NU1015` | `ManagePackageVersionsCentrally` is not `true`, so NuGet does not read the central file |
| `NU1506` | The same package is there twice. In a nested file, use `Update` instead of `Include` |

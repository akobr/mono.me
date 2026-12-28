# Coding standards

One set of rules for the whole mono-repository, checked in every build. A new project follows them from its first line, because nothing has to be added to it.

`mrepo new repository` prepares the rules. In an existing repository, create the same files by hand.

## What checks the code

| Part | What it checks | Where the rules are |
| -- | -- | -- |
| [EditorConfig](https://editorconfig.org/) | Formatting, naming and the code style of C#, in the editor and in the build | `.editorconfig` |
| [StyleCop](https://github.com/DotNetAnalyzers/StyleCopAnalyzers) | Layout, order and readability of the code | `stylecop.json`, `src/.stylecop/GlobalStylecopSuppressions.cs`, `.editorconfig` |
| [Sonar](https://rules.sonarsource.com/csharp) | Bugs, code smells and vulnerabilities. Test projects are left out | `.editorconfig` |

StyleCop and Sonar are NuGet packages. The root `Directory.Build.props` adds them to every project, and their versions are in `Directory.Packages.props`:

```xml
<ItemGroup Condition=" '$(EnableStyleCop)' != 'false' ">
  <PackageReference Include="StyleCop.Analyzers" PrivateAssets="all" />
  <Compile Include="$(RepoRoot)\src\.stylecop\GlobalStylecopSuppressions.cs" Visible="False" />
  <AdditionalFiles Include="$(RepoRoot)\stylecop.json" Visible="False" />
</ItemGroup>
```

The features `stylecop` and `sonar` in `mrepo.json` only record the choice. To add or remove an analyzer later, change `Directory.Build.props`.

## Change a rule

The findings are warnings. Set the severity of one rule in `.editorconfig`, for the whole repository or for some folders:

```ini
[*.cs]
# fail the build when braces are missing
dotnet_diagnostic.SA1503.severity = error
# do not report the order of members
dotnet_diagnostic.SA1202.severity = none

[**/test/**.cs]
# names of tests can have underscores
dotnet_diagnostic.CA1707.severity = none
```

The severities are `error`, `warning`, `suggestion`, `silent` and `none`.

StyleCop has some settings of its own in `stylecop.json`. The generated file wants the `using` directives outside of the namespace, with `System` first, and no documentation comments.

## Leave a rule out

| For | How |
| -- | -- |
| one place | `#pragma warning disable SA1503`, and `restore` after it |
| all projects | `none` in `.editorconfig`, or a line in `src/.stylecop/GlobalStylecopSuppressions.cs` |
| one project | Its own `.editorconfig` in the folder of the project |

## Switch an analyzer off for a project

Useful for generated code, or for a project that you have just moved into the repository:

```xml
<PropertyGroup>
  <EnableStyleCop>false</EnableStyleCop>
  <EnableSonar>false</EnableSonar>
</PropertyGroup>
```

Put it into the project file. For a whole workstead, put it into a `Directory.Build.props` in the folder of the workstead. MSBuild stops at the first file with this name, so import the root one there:

```xml
<Project>
  <Import Project="$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))" />
  <PropertyGroup>
    <EnableStyleCop>false</EnableStyleCop>
  </PropertyGroup>
</Project>
```

## Make the rules strict

Warnings that nobody has to fix only pile up. When the repository is clean, let the CI/CD build fail on every warning:

```bash
dotnet build src -p:TreatWarningsAsErrors=true
```

To try it on your computer, add `--no-incremental`. Otherwise the projects that are already built are not checked again, and the build succeeds in spite of their warnings.

For an existing codebase, start with the rules as suggestions and raise them one by one.

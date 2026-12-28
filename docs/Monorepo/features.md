# Features

The list of currently supported features:

- [versioning](versioning.md) based on git
- [centralized management of dependencies](dependency-management.md)
- [releasing](releasing.md) with release notes generated from the commits
- [machine-friendly builds](building.md)
- [CI/CD builds triggered by commits](triggers.md): only what a change affects, with the reason for each build
- support for StyleCop and Sonar code analyzers, see [coding standards](coding-standards.md)
- [unit-testing](good-habits.md#unit-testing) support (TUnit, xUnit, and NUnit)

## Minor features

- possibility to use full project name or build namespaces based on the folder structure
- [custom configuration](mrepo-json.md#items) per each workstead or project: scripts, suppressed namespaces, a startup project
- a custom .NET version for new projects

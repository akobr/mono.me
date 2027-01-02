# Road map of mrepo

The expected list and the order of new features.

The versions here are steps of the plan, not versions of the published package. The items of version 1.1 are done in the `main` branch.

## Version 1.1

- [trigger system for CI/CD builds](https://github.com/akobr/mono.me/blob/main/docs/Monorepo/triggers.md) realized as git changes (traceable and transparent)
- better and detailed [documentation](https://github.com/akobr/mono.me/blob/main/docs/Monorepo/README.md), especially for [releasing system](https://github.com/akobr/mono.me/blob/main/docs/Monorepo/releasing.md)

## Version 1.2

- the entire release process [without a person from a CI/CD pipeline](https://github.com/akobr/mono.me/blob/main/docs/Monorepo/releasing.md#release-from-a-pipeline) (done in the `main` branch)
- performance updates for large repositories
- extend configurability

## Other planned features

- native support for infrastructure in [Pulumi](https://www.pulumi.com/)
- native support for generating and updating solution filters
- automatically update solution file on a new content (.slnx)

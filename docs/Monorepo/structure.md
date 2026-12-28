# The structure of a mono-repo

> The correct and flexible tree structure of a mono-repo is one of its most important concepts. It is what separates a good mono-repo from a bad one. It allows you to define new tooling and use it in an easy way, and to add or extract content.

- a mono-repo
  - .artifacts
  - .azuredevops/pipelines
  - .mrepo
  - docs
  - src

The concept of a mono-repository structure is using **worksteads and projects**. Where workstead is a grouping concept of multiple projects or other worksteads. You can imagine a workstead as a business project which contains all necessary coding projects (libraries, packages, and applications) inside.

The most important folder of a repository is `src` which contains all code, all worksteads and projects. It is recommended to use *"siblings folders to source"*, a folder with mirrored structure as `src` and its content is related to worksteads and projects, but not the code itself. Simplest example is `docs` folder with Markdown documentation for the projects and their release notes. The second example could be `.azuredevops/pipelines` to carry all CI/CD pipelines for all deliverables.

Another recommendation is to use one centralized place to hold all artifacts from all the code of the mono-repository. This can be simply used as source for continuous deployment or as a package source for other solution. In the mono-repository structure it is `.artifacts` folder.

> There is a simple naming convention for the non-code content of a mono-repository, each folder or file uses `lower-case-name`, but a code should follow the convention used by the technical stack, e.g. MsBuild and .NET names use `PascalCase` and it is a good habit to follow namespace/packages structure in folders.

All content that is not directly related to the code is placed in folders with a dot at the beginning, for example `.github` or `.mrepo`. The same notation allows you to add custom content directly into the `src` folder, which the lists and trees of the tool leave out.

## How the tool sees the folders

There is no list of worksteads and projects. `mrepo` recognizes them by the folders:

| Folder | Item |
| -- | -- |
| The root, and every folder outside of `src` | The repository |
| Each folder directly in `src` | A workstead, always |
| A deeper folder with a folder `src`, or with a project file (`*.*?proj`) in it | A project, with everything below it |
| Any other deeper folder | A workstead inside of a workstead |
| Names that start with a dot, `bin` and `obj` | Nothing |

- A project cannot be directly in `src`, it needs a workstead above it.
- The command works with the item of the current folder: in `src/Shop/Api/test` it is the project `Shop/Api`.
- `Shop/Api`, the path without `src`, is the name of the project in tags, branches and release notes. Each folder is written as it is on the disk.
- A folder outside of `src` can be an item as well, when it has an entry in [mrepo.json](mrepo-json.md#items).
- `mrepo list --tree` shows the result.

## Example of src content

Let's consider a simple example of a mono-repository with a solution of table reservation system for restaurants and their customers. The entire problem is separated into two worksteads, one with application for customers where a table reservation can happen and the second part is administration desktop application for restaurants.

- src
  - restaurant
    - Core.Lib
      - src
      - test
    - Admin.App
      - infra
      - src
      - test
      - testasset
  - customer
    - Reservation.App
      - infra
      - build
      - src
      - test
      - testint

As you can see the mono-repository contains two worksteads and three projects. The structure of a project usually has two folders, `src` and `test`, but this can be extended if you need more content than just the code itself and unit tests for it.

The restaurant workstead consists of a core library and administration application (two projects). The administration application needs a custom asset for the unit tests which is located inside sub-folder `testasset`.

Customer part of the problem is represented as the second workstead with just one project which represents a web-based application with a custom `build` tooling and custom integration tests inside `testint`.

> If you are planning to use [Infrastructure as Code](https://en.wikipedia.org/wiki/Infrastructure_as_code), that is definitely a good idea and an effort which will pay you back multiple times. Possible technologies are [Pulumi](https://www.pulumi.com/) (my favourite) or [Terraform](https://www.terraform.io/). Please follow the same concept and place the infrastructure of each project into its `infra` sub-folder.

In the Visual Studio solution we will see a total of seven projects.

- restaurant
  - Core.Lib.csproj
  - Core.Lib.Tests.csproj
  - Admin.App.csproj
  - Admin.App.Tests.csproj
- customer
  - Reservation.App.csproj
  - Reservation.App.Tests.csproj
  - Reservation.App.IntegrationTests.csproj

`mrepo new project` creates the project and its unit tests. The name of the workstead is in the assembly name and in the namespace, `restaurant.Core.Lib`, not in the name of the file. The solution file and the integration tests are up to you.

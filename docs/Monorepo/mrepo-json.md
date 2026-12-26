# Configuration of the monorepo

All configuration for the monorepo, his behaviour and CLI toolset is done by one JSON config file `mrepo.json` in the root of the repository.

```json
{
  "repo": {
    "name": "mono.me",
    "description": "My personal mono-repository with most of my projects.",
    "prefix": "Company", // optional and custom namespace prefix to use for all projects
    "features": [
        // a list of features used in the mono-repo
        "git-version",
        "packages",
        "build-traversal"
    ],
    "shell": "pwsh", // optional, the shell of all scripts; the default is powershell on Windows and pwsh elsewhere
    "scripts": { /* add any global scripts here */ }
  },
  "release": {
    "branches": [
      "^refs/heads/main$"
    ],
    "changes": {
      "major": [ /* custom major commit message types */ ],
      "minor": [ "feat" ],
      "patch": [ "fix", "perf", "refactor" ],
      "harmless": [ "style", "test", "build", "ci", "docs", "chore" ]
    },
    // url template used for mapping of issue IDs in git history
    "issueUrlTemplate": "https://app.clickup.com/t/{0}"
  },
  // which commits start which builds, see triggers.md
  "triggers": {
    "shared": [ "global.json", "nuget.config", "mrepo.json" ],
    "ignore": [ "**/*.md" ],
    "events": {
      "verify": {
        "stage": 1,
        "on": [ { "pullRequest": {} }, { "push": { "branches": [ "main" ] } } ]
      }
    }
  },
  "types": {
    // add custom types of items here (workstead, project)
    "dotnet-project": {
      "custom": {
        "filePattern": "*.*?proj",
        "useFullProjectName": false,
        "dotnetVersion": 10
      },
      "scripts": {
        "build": "dotnet build src",
        "clean": "dotnet clean src",
        "pack": "dotnet pack src",
        "restore": "dotnet restore src",
        "run": "dotnet run src",
        "test": "dotnet test --project test"
      }
    }
  },
  "items": [
    // your worksteads/projects configuration is going to be here
    {
      "path": "src/Monorepo",
      "name": "Monorepo",
      "description": "Tooling around mono-repository.",
      "scripts": { "test": "dotnet test" },
      // what the item needs and no project file says: items, folders, files or patterns
      "dependencies": [ "docs/Monorepo/schema.json" ],
      // run the script "test" when something in the item is affected
      "events": { "verify": { "script": "test" } }
    },
    {
      "path": "src/Cetris",
      "name": "Cetris",
      "description": "The intersection of the legendary game Tetris + Command line = Cetris."
    }
  ]
}

```

The sections `triggers`, `events` and `dependencies` are explained in [Triggers](triggers.md#configuration).

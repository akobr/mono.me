# Build system

The build system is a combination of a couple of concepts: 

- From .net point of view the most important is **msbuild** system which is used as main actor and the runtime of building any .net content. The toolkit calls **dotnet CLI** to perform the builds.
- Any other technology can be connected to the toolkit by **custom scripts**.
  - Scripts can be defined as in-line scripts directly in [mrepo.json](mrepo-json.md) configuration file or complex script files in `.mrepo/scripts`.
  - Scripts run in **PowerShell**: Windows PowerShell (`powershell`) on Windows, PowerShell 7 (`pwsh`) elsewhere. Another shell for all scripts is set by `repo/shell`: `pwsh`, `bash`, `sh` or `cmd`.
  - The exit code of a script is the exit code of `mrepo`. A PowerShell script ends at the first failing cmdlet, and otherwise returns the exit code of the last program it ran; `bash` and `sh` end at the first failing command.
- The dependencies between .net projects are automatically handled by msbuild.
- The dependencies between different platforms and incompatible projects can be explicitly defined in [mrepo.json](mrepo-json.md) configuration file as `item/dependencies`. They decide [which builds a commit starts](triggers.md#which-items-are-affected); `mrepo build` does not build them first.
- Builds in CI/CD are started by commits, see [triggers](triggers.md).


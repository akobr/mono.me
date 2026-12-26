# Commit messages (conventional)

The first line of a commit message follows the [conventional commits](https://www.conventionalcommits.org):

```
<type>(<scope>)!: <description>
```

- The **type** decides how the [version of a release](releasing.md) grows, by `release/changes` in [mrepo.json](mrepo-json.md): `feat` is a minor change, `fix`, `perf` and `refactor` are patches, and `style`, `test`, `build`, `ci`, `docs` and `chore` release nothing.
- The **scope** is optional and free: `fix(ui.admin): …`, `feat(api, cli): …`.
- `!` after the type or the scope, or `BREAKING CHANGE` in the message, marks a breaking change, which is a major one.
- `release` is the type of the commit that `mrepo release` creates.

## Trailers

A line at the end of the message can ask for a build, although no file changed:

```
ci: deploy the shop again after the outage

Mrepo-Trigger: deploy src/Shop/Web
```

See [triggers](triggers.md#start-something-without-a-change).

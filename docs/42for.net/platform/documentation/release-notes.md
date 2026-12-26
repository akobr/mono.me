---
pageClass: dev-guide
---

# Release notes of the .NET packages

What behaves differently in a new version of the .NET packages, and how to get the old behavior back. The newest version comes first. The admin UI has [release notes of its own](/platform/release-notes).

## The next prerelease of 0.10 {#polling-every-2-minutes}

**In `42.Platform.Storyteller.Configuration` and `42.Platform.Storyteller.Hosting`.**

### Polling every 2 minutes instead of every 30 seconds

Without an interval of your own, the configuration provider, the subscriptions of a worker (`AddSubscriptions`) and the watches of both catalogs (`WatchAsync`, `WatchExecutionsAsync`) now ask the platform every 2 minutes. That is 720 requests a day per process and configuration instead of 2,880.

- **What you notice.** A change reaches your app after a minute on average, and after 2 minutes and 12 seconds at the latest. It used to be 33 seconds at the latest.
- **What to check.** When you change a password, keep the old one valid for about 5 minutes, or for about 1 hour and 5 minutes behind a Key Vault reference. See [how fast a change arrives](configuration#how-fast-does-a-change-arrive).
- **An interval that you set** works as before, in code and in `STORYTELLER_REFRESH_INTERVAL`, and `0` still turns polling off.

To go back to 30 seconds:

| What polls | Set |
| --- | --- |
| The configuration provider | `STORYTELLER_REFRESH_INTERVAL=30s`, or `options.RefreshInterval = TimeSpan.FromSeconds(30)` in `builder.Configuration.AddStoryteller(…)` or `builder.AddStoryteller(…)`; `builder.Services.AddStoryteller(…)` ignores it |
| The subscriptions of a worker | `options.PollInterval = TimeSpan.FromSeconds(30)` in `AddSubscriptions` |
| A watch of a catalog | the argument `pollInterval` of `WatchAsync` or `WatchExecutionsAsync`: `TimeSpan.FromSeconds(30)` |

### A failed read is tried again sooner

A poll that fails for a passing reason (the network, a timeout, `429`, most of `5xx`) is followed by another one about 15, 30 and 60 seconds after the first failure, and only then by the normal interval. That holds for an interval of your own too, unless it is shorter anyway. A poll never comes before the time that the platform asked for with `Retry-After`.

A wrong key or a refused credential (`404`, `401`, `403`) waits for the normal interval, because asking sooner gets the same answer.

### Older versions

Versions before this one keep polling every 30 seconds until you update them. `STORYTELLER_REFRESH_INTERVAL=2m`, `PollInterval` and `pollInterval` bring the new pace to them too, without the sooner retries.

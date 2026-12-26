# Storyteller hosting for .NET

Reads who a process is in the 2S Platform Storyteller, any annotation and its descendants, and the subscriptions of a responsibility. `IExecutionContext` reads the annotation of `STORYTELLER_KEY` and its ancestors, each as the typed snapshot of its type, and tells whether the subscription is in effect. `IStorytellerCatalog` reads any annotation, and lists or watches the descendants of any annotation by a target, such as `StorytellerTarget.UnitsOf("rst.invoicing")`. `ISubscriptionCatalog` reads executions and streams the subscriptions of a responsibility in a context. `IStorytellerSubscriptions` keeps the resolved document and the named options of every subscription in memory, for a worker that serves many subjects. It builds on the configuration provider `42.Platform.Storyteller.Configuration`.

## Install

```powershell
dotnet add package 42.Platform.Storyteller.Hosting --prerelease
```

## Program.cs

A service of one subject:

```csharp
using _42.Platform.Storyteller.Sdk.Hosting;

var builder = WebApplication.CreateBuilder(args);

// The provider loads the configuration of STORYTELLER_KEY into IConfiguration; who am I, the catalog and the
// documents go into the container.
builder.AddStoryteller();

var app = builder.Build();

app.MapGet("/subscription", async (IExecutionContext self, CancellationToken cancellationToken) =>
{
    var context = await self.GetAsync(cancellationToken);
    return context.GetSubscriptionStatus(DateTimeOffset.UtcNow).ToString();
});

app.Run();
```

A worker for every subject of a responsibility, with `STORYTELLER_KEY=@house.main.default.rst.invoicing`:

```csharp
// IStorytellerSubscriptions, and IOptionsMonitor<InvoicingOptions>.Get(subject) bound to each subject's document.
builder.Services.AddStoryteller()
    .AddSubscriptions("production")
    .AddSubjectOptions<InvoicingOptions>("invoicing");
```

- `IStorytellerSubscriptions.WatchAsync` gives `Added` for every current subscription, then `Added`, `Changed` and `Removed` as they happen, each with the subject's execution, usage and document.
- A watcher catches the failures of `Get(subject)` per subject: `OptionsValidationException` for a subject that left since the event, `StorytellerConfigurationException` for a document that does not bind. One tenant's document must not stop the host that serves every tenant.
- Who am I's `GetEffectiveTimeZone()` gives the time zone of the key: the first `TimeZone` that is set on its annotation or on an ancestor, the nearest first. It is `null` when none sets one, so the fallback is the caller's, for example `?? "UTC"`.
- `GetSubscriptionStatus(now, StorytellerStatusScope.Chain)` counts every ancestor of the key, so a disabled subject, context or responsibility stops what is under it, and `FindInactiveAnnotation` names the annotation that does. The catalog's `GetWithAncestorsAsync` and `ListWithAncestorsAsync` give the same for any key and for the descendants of a target, and a target with `RequiringActiveAncestors()` lists and watches only the descendants under active ancestors: a watch removes a descendant when an ancestor ends, names that ancestor, and adds the descendant again when all are active.
- The settings are the provider's: `STORYTELLER_ENDPOINT`, `STORYTELLER_KEY` and the variables of the machine's credential, or the same options in code.
- Who am I and the catalogs need `Annotation.Read`; the subscriptions also need `Configuration.Read`, and `Secrets.Read` for secrets. The informer needs an unrestricted machine, or one restricted to the responsibility. A machine restricted to an annotation targets that annotation and those under it.
- A new child does not move its parent's `Modified`, so a watch raises no change of the parent for it: watch the children's type instead.
- The subscriptions poll, every 2 minutes by default (`PollInterval`), so a change arrives after a minute on average. After a failed read they keep the last good document of a subject. A temporary failure (the network, a timeout, `429`, most of `5xx`) is tried again about 15, 30 and 60 seconds later, any other at the interval.
- It uses internals of `42.Platform.Storyteller.Configuration`, and depends on the Configuration package built from the same commit, which has its own version number. Let Hosting bring it: do not reference or update `42.Platform.Storyteller.Configuration` on its own to another version. The dependency is not pinned exactly yet, so NuGet would accept a newer one, which can fail at run time.

## Documentation

Who am I, the catalogs and their informers, the subscriptions and their named options, scopes, cost and limits: [Hosting for .NET](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/hosting.md).

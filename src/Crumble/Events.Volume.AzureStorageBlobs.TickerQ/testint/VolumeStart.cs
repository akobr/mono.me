namespace _42.Crumble.Events.Volume.AzureStorageBlobs.TickerQ.IntegrationTests;

/// <summary>What a crumb got from the event that started it, and what it read.</summary>
public sealed record VolumeStart(string Path, string ContextKey, IReadOnlyDictionary<string, object> Properties, string? Content = null);

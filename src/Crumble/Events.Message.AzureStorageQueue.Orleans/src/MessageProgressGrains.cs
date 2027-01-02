namespace _42.Crumble;

/// <summary>Keeps the crumbs that are left for a message in its <see cref="IMessageProgressGrain"/>, so that each silo knows them.</summary>
internal sealed class MessageProgressGrains(IGrainFactory grains) : IMessageProgress
{
    public Task<string[]?> GetCrumbsLeft(string key) => GetGrain(key).GetCrumbsLeft();

    public Task SaveCrumbsLeft(string key, string[] crumbKeys) => GetGrain(key).SaveCrumbsLeft(crumbKeys);

    public Task Clear(string key) => GetGrain(key).Clear();

    private IMessageProgressGrain GetGrain(string key) => grains.GetGrain<IMessageProgressGrain>(key);
}

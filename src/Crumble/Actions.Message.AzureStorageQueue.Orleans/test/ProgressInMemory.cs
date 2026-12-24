namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.UnitTests;

/// <summary>The crumbs that are left for one message, and the calls that its deliveries made.</summary>
internal sealed class ProgressInMemory : IMessageProgressGrain
{
    public string[]? Left { get; private set; }

    public List<string> Calls { get; } = [];

    public Exception? ReadFailure { get; set; }

    public Task<string[]?> GetCrumbsLeft()
    {
        Calls.Add("read");
        return ReadFailure is null ? Task.FromResult(Left) : Task.FromException<string[]?>(ReadFailure);
    }

    public Task SaveCrumbsLeft(string[] crumbKeys)
    {
        Calls.Add("save");
        Left = crumbKeys;
        return Task.CompletedTask;
    }

    public Task Clear()
    {
        Calls.Add("clear");
        Left = null;
        return Task.CompletedTask;
    }
}

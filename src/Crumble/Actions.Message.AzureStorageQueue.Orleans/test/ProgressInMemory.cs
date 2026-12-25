namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.UnitTests;

/// <summary>The crumbs that are left for one message, and the calls that its deliveries made.</summary>
internal sealed class ProgressInMemory : IMessageProgressGrain
{
    public string[]? Left { get; private set; }

    public List<string> Calls { get; } = [];

    public Exception? ReadFailure { get; set; }

    public Exception? ClearFailure { get; set; }

    /// <summary>Gets or sets what each call waits for.</summary>
    public Task Answer { get; set; } = Task.CompletedTask;

    public async Task<string[]?> GetCrumbsLeft()
    {
        Calls.Add("read");
        await Answer;
        return ReadFailure is null ? Left : throw ReadFailure;
    }

    public async Task SaveCrumbsLeft(string[] crumbKeys)
    {
        Calls.Add("save");
        await Answer;
        Left = crumbKeys;
    }

    public async Task Clear()
    {
        Calls.Add("clear");
        await Answer;
        Left = ClearFailure is null ? null : throw ClearFailure;
    }
}

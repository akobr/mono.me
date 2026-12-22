namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>Writes down each call by key, as generated code makes it.</summary>
public sealed class RecordingFlowClient : IFlowClient
{
    public List<string> Calls { get; } = [];

    public Task ExecuteCrumbAsync(string crumbKey) => Record<int>($"Execute({crumbKey})");

    public Task ExecuteCrumbAsync<TInput>(string crumbKey, TInput input) => Record<int>($"Execute<{typeof(TInput).Name}>({crumbKey}, {input})");

    public Task<TOutput> ExecuteCrumbAsync<TOutput>(string crumbKey) => Record<TOutput>($"Execute<{typeof(TOutput).Name}>({crumbKey})");

    public Task<TOutput> ExecuteCrumbAsync<TInput, TOutput>(string crumbKey, TInput input) => Record<TOutput>($"Execute<{typeof(TInput).Name}, {typeof(TOutput).Name}>({crumbKey}, {input})");

    public Task<string> StartCrumbAsync(string crumbKey) => Record<string>($"Start({crumbKey})");

    public Task<string> StartCrumbAsync<TInput>(string crumbKey, TInput input) => Record<string>($"Start<{typeof(TInput).Name}>({crumbKey}, {input})");

    private Task<T> Record<T>(string call)
    {
        Calls.Add(call);
        return Task.FromResult<T>(default!);
    }
}

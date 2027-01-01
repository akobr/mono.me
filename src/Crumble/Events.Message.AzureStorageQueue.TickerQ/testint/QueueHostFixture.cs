namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>The application whose crumbs run for the messages of the linked tests.</summary>
public sealed class QueueHostFixture : AzuriteFixture
{
    private QueueApplication? _application;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _application = await QueueApplication.StartAsync(this);
    }

    public override async ValueTask DisposeAsync()
    {
        if (_application is not null)
        {
            await _application.DisposeAsync();
        }

        await base.DisposeAsync();
    }
}

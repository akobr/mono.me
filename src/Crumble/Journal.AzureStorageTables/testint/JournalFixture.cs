using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace _42.Crumble.Journal.AzureStorageTables.IntegrationTests;

/// <summary>A host whose journal stores inputs and outputs.</summary>
public sealed class JournalFixture : AzuriteFixture
{
    private IHost? _host;

    public IJournalClient Journal => _host!.Services.GetRequiredService<IJournalClient>();

    public TablesJournalReader Reader => _host!.Services.GetRequiredService<TablesJournalReader>();

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _host = await StartHostAsync(static settings => settings.IsFullStoreEnabled = true);
    }

    public override async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        await base.DisposeAsync();
    }
}

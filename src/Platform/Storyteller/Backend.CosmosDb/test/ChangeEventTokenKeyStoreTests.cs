#nullable enable

using System.Security.Cryptography;
using System.Threading.Tasks;
using _42.Platform.Storyteller.ChangeEvents;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The key of the watch's resume tokens in the container core (spec 424-49, section 7): stored once, the second instance
// that tries to store one reads the first one's, and the instances' protectors read each other's tokens.
public class ChangeEventTokenKeyStoreTests(Startup startup)
    : BaseTestsClass(startup)
{
    [Fact]
    public async Task TheKey_IsStoredOnce_AndSharedByTheInstances()
    {
        var store = Context.Services.GetRequiredService<IChangeEventTokenKeyStore>();
        store.Should().BeOfType<CosmosChangeEventTokenKeyStore>();

        // another test of the run may have stored it first
        var mine = RandomNumberGenerator.GetBytes(ChangeEventResumeTokenProtector.KeySize);
        var created = await store.TryCreateAsync(mine);
        var stored = await store.GetAsync();

        stored.Should().NotBeNull().And.HaveCount(ChangeEventResumeTokenProtector.KeySize);

        if (created)
        {
            stored.Should().Equal(mine);
        }

        (await store.TryCreateAsync(RandomNumberGenerator.GetBytes(ChangeEventResumeTokenProtector.KeySize))).Should().BeFalse();
        (await store.GetAsync()).Should().Equal(stored);

        var token = ChangeEventResumeToken.Create(TestConstants.Organization, "crm", Constants.DefaultViewName, 42);
        var issued = await new ChangeEventResumeTokenProtector(store).ProtectAsync(token);
        (await new ChangeEventResumeTokenProtector(store).TryUnprotectAsync(issued)).Should().Be(token);
    }
}

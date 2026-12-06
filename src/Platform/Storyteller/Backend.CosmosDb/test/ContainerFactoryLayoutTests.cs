#nullable enable

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The layout check of DbCreator over a database of Moq (no emulator starts, none is wiped): the containers of the layout
// before the shared one, and organizations, events or leases with other partition keys, which the code that uses them
// could not address.
public class ContainerFactoryLayoutTests
{
    [Fact]
    public async Task FindLayoutProblems_TheSharedLayout_FindsNone()
    {
        var factory = Factory(
            new ContainerProperties("core", "/PartitionKey"),
            new ContainerProperties("organizations", ["/Organization", "/PartitionKey"]),
            new ContainerProperties("events", ["/Organization", "/PartitionKey"]),
            new ContainerProperties("leases", "/id"));

        (await factory.FindLayoutProblemsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task FindLayoutProblems_ContainersWithOtherKeysOrOfTheEarlierLayout_AreReported()
    {
        var factory = Factory(
            new ContainerProperties("core", "/PartitionKey"),
            new ContainerProperties("organizations", ["/Organization", "/PartitionKey"]),
            new ContainerProperties("org.legacy", "/PartitionKey"),
            new ContainerProperties("events", "/PartitionKey"),
            new ContainerProperties("leases", "/PartitionKey"));

        var problems = await factory.FindLayoutProblemsAsync();

        problems.Should().HaveCount(3);
        problems[0].Should().Contain("'events'").And.Contain("/PartitionKey").And.Contain("/Organization, /PartitionKey");
        problems[1].Should().Contain("'leases'").And.Contain("/id");
        problems[2].Should().Contain("'org.legacy'");
    }

    private static ContainerFactory Factory(params ContainerProperties[] containers)
    {
        var page = new Mock<FeedResponse<ContainerProperties>>();
        page.Setup(response => response.GetEnumerator()).Returns(() => containers.AsEnumerable().GetEnumerator());

        var iterator = new Mock<FeedIterator<ContainerProperties>>();
        iterator.SetupSequence(feed => feed.HasMoreResults).Returns(true).Returns(false);
        iterator.Setup(feed => feed.ReadNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(page.Object);

        var database = new Mock<Database>();
        database
            .Setup(db => db.GetContainerQueryIterator<ContainerProperties>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<QueryRequestOptions>()))
            .Returns(iterator.Object);

        var client = new Mock<CosmosClient>();
        client.Setup(cosmos => cosmos.GetDatabase(CosmosConstants.DatabaseName)).Returns(database.Object);
        var clientProvider = Mock.Of<ICosmosClientProvider>(provider => provider.Client == client.Object);

        return new ContainerFactory(clientProvider, Options.Create(new CosmosDbOptions()));
    }
}

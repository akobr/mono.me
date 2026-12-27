using System.Buffers.Binary;
using System.Globalization;
using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

/// <summary>Where the journal keeps a run: a row of a table, and a blob for its input and for its output.</summary>
internal static class JournalStorage
{
    public const string TableName = "Crumbs";

    /// <summary>A container of its own, which can have access rights and a rule for old blobs of its own.</summary>
    public const string ContainerName = "crumble-journal";

    public const string Input = "input";

    public const string Output = "output";

    private static readonly long MaxMilliseconds = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    /// <summary>
    /// Gets the container of the inputs and outputs. It takes the client only now, because an application without the full
    /// store mode can have none, or only one with a name, which the services then refuse to give.
    /// </summary>
    /// <param name="services">The services of the application.</param>
    /// <param name="advice">What else the caller can do when there is no client. It becomes the end of the message.</param>
    public static BlobContainerClient GetContainer(IServiceProvider services, string? advice = null)
    {
        var account = services.GetService<BlobServiceClient>()
            ?? throw new InvalidOperationException(
                $"The inputs and outputs of crumbs are blobs, so the journal needs a {nameof(BlobServiceClient)} in the services of the application. {advice}".TrimEnd());

        return account.GetBlobContainerClient(ContainerName);
    }

    /// <summary>Gets the day in the id of a run. So a run is found by its id alone, however long its start had to wait.</summary>
    /// <returns>Whether the id has a day: only a GUID of version 7 has one.</returns>
    public static bool TryGetDay(Guid executionId, out DateOnly day)
    {
        Span<byte> bytes = stackalloc byte[16];
        executionId.TryWriteBytes(bytes, bigEndian: true, out _);
        var milliseconds = BinaryPrimitives.ReadInt64BigEndian(bytes) >>> 16;

        if (executionId.Version != 7 || milliseconds > MaxMilliseconds)
        {
            day = default;
            return false;
        }

        day = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime);
        return true;
    }

    /// <summary>Gets the day in the id of a run, or the day of its start when the id has none.</summary>
    public static DateOnly GetDay(Guid executionId, DateTimeOffset startTime)
    {
        return TryGetDay(executionId, out var day) ? day : DateOnly.FromDateTime(startTime.UtcDateTime);
    }

    public static string GetPartitionKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string GetRowKey(Guid executionId) => executionId.ToString("D");

    /// <param name="day">The day of the run.</param>
    /// <param name="executionId">The id of the run.</param>
    /// <param name="part">Either <see cref="Input"/> or <see cref="Output"/>.</param>
    public static string GetBlobName(DateOnly day, Guid executionId, string part)
    {
        return $"{GetPartitionKey(day)}/{GetRowKey(executionId)}/{part}.json";
    }
}

#nullable enable

using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The certificate records that were kept next to the machines until 424-437, as a database can still hold them until
// their ttl removes them.
internal static class RetiredCertificateRecords
{
    public static async Task StoreAsync(OrganizationContainer repository, string project, string machineId, string thumbprint)
    {
        var partition = $"{project}.access";
        var record = new JObject
        {
            ["id"] = $"mcert.{thumbprint}",
            ["PartitionKey"] = partition,
            ["Organization"] = repository.Organization,
            ["ttl"] = (int)TimeSpan.FromDays(120).TotalSeconds,
            ["MachineAccessId"] = machineId,
            ["Thumbprint"] = thumbprint,
            ["SerialNumber"] = "0123456789ABCDEF",
            ["NotBefore"] = DateTimeOffset.UtcNow.AddMinutes(-1),
            ["NotAfter"] = DateTimeOffset.UtcNow.AddDays(90),
            ["IsRevoked"] = false,
            ["Scopes"] = new JArray("AnnotationRead", "ConfigurationRead"),
            ["CredentialKind"] = "Certificate",
        };

        await repository.Container.UpsertItemAsync(record, repository.Key(partition));
    }
}

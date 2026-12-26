using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

// The certificate of a machine, read from the machine document: the one document that its create, its renewal and its
// delete write (424-437). Never cached: a renewed certificate is presented right after the renewal, to any instance, and
// the certificate of a deleted machine must be refused. Another instance sees a write as soon as its read does (Session
// consistency). It costs one point read per request with a certificate.
public class CosmosClientCertificateStore : IClientCertificateStore
{
    // The certificate records that were kept next to the machines until 424-437. Nothing writes or reads them any more,
    // and Cosmos DB removes each by its ttl, 30 days after its certificate expired. Until then the list of the machines
    // has to leave them out.
    public const string RetiredRecordIdPrefix = "mcert.";

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerOptions _serializerOptions;

    public CosmosClientCertificateStore(
        IContainerRepositoryProvider repositoryProvider,
        IOptions<JsonSerializerOptions> serializerOptions)
    {
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
    }

    public async Task<CertificateRecord?> GetByMachineAccessIdAsync(string organization, string project, string machineAccessId)
    {
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var machine = await repository.Container.TryReadItemAsync(
            machineAccessId,
            repository.Key($"{project}.access"),
            stream => stream.DeserializeSystemTextJson<MachineAccessEntity>(_serializerOptions));

        return machine?.ToCertificateRecord();
    }
}

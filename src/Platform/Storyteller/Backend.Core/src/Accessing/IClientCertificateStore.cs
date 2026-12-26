namespace _42.Platform.Storyteller.Accessing;

// The certificate of a machine, as the document of the machine holds it now. Only a read: a create, a renewal and a
// delete of the machine are the writes, so there is no second copy that could say something else.
public interface IClientCertificateStore
{
    // Null when the machine does not exist, or has no certificate of its own.
    Task<CertificateRecord?> GetByMachineAccessIdAsync(string organization, string project, string machineAccessId);
}

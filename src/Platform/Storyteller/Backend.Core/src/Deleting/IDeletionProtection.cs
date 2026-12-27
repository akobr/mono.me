using System.Diagnostics.CodeAnalysis;

namespace _42.Platform.Storyteller.Deleting;

// Targets the deployment protects (the exhibition): a delete and a purge request answer 409 ExhibitionInUse, and the
// worker leaves such a job Pending.
public interface IDeletionProtection
{
    // The access point key is an organization or organization.project; the organization of a protected project is
    // protected too, since its deletion removes the project. Reason says why, for the answer and the job's LastError.
    bool IsProtected(string accessPointKey, [NotNullWhen(true)] out string? reason);

    // How long the worker leaves the job of a protected target before it asks again.
    TimeSpan GetRetryDelay(string accessPointKey) => DeletionTiming.ProtectedRetry;
}

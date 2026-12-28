namespace _42.Platform.Storyteller.Accessing;

// Whom and what a write consent is about: the client app (its exact client id) that acts through the actor for the
// account, in one project.
public sealed record WriteConsentParty(string AccountId, string ActorId, string ClientId, string Organization, string Project)
{
    public string AccessPointKey => $"{Organization}.{Project}";
}

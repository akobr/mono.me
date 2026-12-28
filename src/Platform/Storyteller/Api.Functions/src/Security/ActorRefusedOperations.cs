using System.Collections.Frozen;

using _42.Platform.Storyteller.Api.V1;

namespace _42.Platform.Storyteller.Api.Security;

// The functions no actor may call for the person, whatever its restrictions, each with the reason its refusal gives:
// deleting, restoring and purging an organization, a project or a view need the person's own sign-in (spec 424-390,
// decision 10), and so does deciding what a client app may write (424-335), or an app would allow itself. The handlers
// refuse every actor (EnsureNoActor), and ActorRestrictionMiddleware answers an actor that may only read with the same
// ActorRestricted instead of ActorReadOnly, so a client sees one code for every actor. Function names, which are their
// operation ids too.
internal static class ActorRefusedOperations
{
    public const string Message = "The token acts for the person through an actor (a client app such as an AI assistant); deleting, restoring and purging an organization, a project or a view needs the person's own sign-in.";

    public const string WriteConsentMessage = "The token acts for the person through an actor (a client app such as an AI assistant); only the person decides what a client app may write, in the admin UI.";

    private static readonly FrozenDictionary<string, string> Messages = new Dictionary<string, string>
    {
        [nameof(DeletionHttp.DeleteAccessPoint)] = Message,
        [nameof(DeletionHttp.RestoreAccessPoint)] = Message,
        [nameof(DeletionHttp.PurgeAccessPoint)] = Message,
        [nameof(ViewDeletionHttp.DeleteView)] = Message,
        [nameof(ViewDeletionHttp.RestoreView)] = Message,
        [nameof(ViewDeletionHttp.PurgeView)] = Message,
        [nameof(WriteConsentsHttp.RevokeWriteConsent)] = WriteConsentMessage,
        [nameof(WriteConsentsHttp.FindWriteConsentRequest)] = WriteConsentMessage,
        [nameof(WriteConsentsHttp.ApproveWriteConsent)] = WriteConsentMessage,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static readonly FrozenSet<string> All = Messages.Keys.ToFrozenSet(StringComparer.Ordinal);

    public static AccessDeniedException Refused(string functionName)
    {
        return new AccessDeniedException(Messages[functionName], ErrorCodes.ActorRestricted);
    }
}

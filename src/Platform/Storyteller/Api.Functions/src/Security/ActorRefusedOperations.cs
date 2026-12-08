using System.Collections.Frozen;

using _42.Platform.Storyteller.Api.V1;

namespace _42.Platform.Storyteller.Api.Security;

// The functions no actor may call for the person, whatever its restrictions: deleting, restoring and purging an
// organization, a project or a view need the person's own sign-in (spec 424-390, decision 10). The handlers refuse every
// actor (EnsureNoActor), and ActorRestrictionMiddleware answers a ReadOnly actor with the same ActorRestricted instead of
// ActorReadOnly, so a client sees one code for every actor. Function names, which are their operation ids too.
internal static class ActorRefusedOperations
{
    public const string Message = "The token acts for the person through an actor (a client app such as an AI assistant); deleting, restoring and purging an organization, a project or a view needs the person's own sign-in.";

    public static readonly FrozenSet<string> All = FrozenSet.ToFrozenSet(
    [
        nameof(DeletionHttp.DeleteAccessPoint),
        nameof(DeletionHttp.RestoreAccessPoint),
        nameof(DeletionHttp.PurgeAccessPoint),
        nameof(ViewDeletionHttp.DeleteView),
        nameof(ViewDeletionHttp.RestoreView),
        nameof(ViewDeletionHttp.PurgeView),
    ],
    StringComparer.Ordinal);

    public static AccessDeniedException Refused()
    {
        return new AccessDeniedException(Message, ErrorCodes.ActorRestricted);
    }
}

namespace _42.Platform.Storyteller.Deleting;

// The stages a purge runs per kind of target, in their order: access first (machines, their credentials), then the data,
// the keys and the archives, then the invitations and the accounts, a sweep of what was written late, and the access
// point last. A view has no access of its own, so its purge removes its data and archives only.
public static class DeletionStages
{
    private static readonly DeletionStage[] AccessPointStages =
    [
        DeletionStage.Machines,
        DeletionStage.Credentials,
        DeletionStage.Data,
        DeletionStage.Keys,
        DeletionStage.Archives,
        DeletionStage.Invitations,
        DeletionStage.Accounts,
        DeletionStage.Sweep,
        DeletionStage.Finalize,
    ];

    private static readonly DeletionStage[] ViewStages =
    [
        DeletionStage.Data,
        DeletionStage.Archives,
        DeletionStage.Sweep,
        DeletionStage.Finalize,
    ];

    // The stages of a kind, without Done.
    public static IReadOnlyList<DeletionStage> For(DeletionTargetKind kind)
    {
        return kind == DeletionTargetKind.View ? ViewStages : AccessPointStages;
    }

    // The stage a job of the kind runs at: its stored stage, or the first stage of the kind after it when the kind
    // skips the stored one (a new view job is stored at Machines). Done stays Done.
    public static DeletionStage Resume(DeletionTargetKind kind, DeletionStage stage)
    {
        if (stage == DeletionStage.Done)
        {
            return DeletionStage.Done;
        }

        foreach (var candidate in For(kind))
        {
            if (candidate >= stage)
            {
                return candidate;
            }
        }

        return DeletionStage.Done;
    }

    // The stage after the given one for the kind; Done after Finalize.
    public static DeletionStage Next(DeletionTargetKind kind, DeletionStage stage)
    {
        foreach (var candidate in For(kind))
        {
            if (candidate > stage)
            {
                return candidate;
            }
        }

        return DeletionStage.Done;
    }
}

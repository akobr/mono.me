using System.Collections.Generic;
using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Annotating;

// The change entries of the annotation writes, which a batch plan with a change context records with the batch of their
// unit; a plan without one never builds them. Only names, causes and deletions: never a value of the annotation or of
// its configuration.
public partial class CosmosAnnotationService
{
    // The entries of a node's unit from its audit entry, which holds the action, the cause and the deletion already:
    // the annotation's entry and, when the unit touches the node's configuration (configurationOperation), the
    // configuration's entry with the same cause and deletion.
    private static IReadOnlyList<ChangeEntry> ChangesOf(AnnotationNode node, AnnotationAuditEntry entry, string? configurationOperation = null)
    {
        return ChangesOf(node, ToChangeOperation(entry.Action), ToChangeCause(entry.Cause), entry.DeletionId, configurationOperation);
    }

    private static IReadOnlyList<ChangeEntry> ChangesOf(
        AnnotationNode node,
        string operation,
        ChangeCause cause,
        string? deletionId,
        string? configurationOperation = null)
    {
        var annotation = ChangeEntry.ForAnnotation(node.KeyText, operation, cause, deletionId);

        return configurationOperation is null
            ? [annotation]
            : [annotation, ChangeEntry.ForConfiguration(node.KeyText, configurationOperation, cause, deletionId: deletionId)];
    }

    // The operations are an open list (clients ignore what they do not know): an action added later keeps its name.
    private static string ToChangeOperation(AnnotationAuditAction action)
    {
        return action switch
        {
            AnnotationAuditAction.Created => ChangeOperations.Created,
            AnnotationAuditAction.Recreated => ChangeOperations.Recreated,
            AnnotationAuditAction.Updated => ChangeOperations.Updated,
            AnnotationAuditAction.Deleted => ChangeOperations.Deleted,
            AnnotationAuditAction.Restored => ChangeOperations.Restored,
            _ => action.ToString(),
        };
    }

    // No cause: the key the write addressed. A kind of cause added later is still a change the write did not address,
    // which is what Cascade says (changed with another key).
    private static ChangeCause ToChangeCause(AnnotationAuditCause? cause)
    {
        return cause?.Kind switch
        {
            null => ChangeCause.Direct,
            AnnotationAuditCauseKind.Ancestor => ChangeCause.Ancestor,
            _ => ChangeCause.Cascade,
        };
    }
}

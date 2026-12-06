using System;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller;

public static class PartitionKeys
{
    public const string TemplatePartitionSuffix = "template";
    public const string KeyValuesPartitionInfix = "kv";
    public const string TransferPartitionSuffix = "transfer";
    public const string EventsPartitionInfix = "events";
    public const string WebhooksPartitionSuffix = "webhooks";

    public static string GetResponsibility(string projectName, string responsibilityName)
    {
        return $"{projectName}.{AnnotationTypeCodes.Responsibility}.{responsibilityName}";
    }

    public static string GetSubject(string projectName, string subjectName)
    {
        return $"{projectName}.{AnnotationTypeCodes.Subject}.{subjectName}";
    }

    public static string GetTemplate(string projectName)
    {
        return $"{projectName}.{TemplatePartitionSuffix}";
    }

    // Key/value pairs of one view; an annotation partition always has ".rst." or ".sbt." after the project, so they never collide.
    public static string GetKeyValues(string projectName, string viewName)
    {
        return $"{projectName}.{KeyValuesPartitionInfix}.{viewName}";
    }

    // Export and import jobs of all views of a project.
    public static string GetTransfer(string projectName)
    {
        return $"{projectName}.{TransferPartitionSuffix}";
    }

    // The change event log of one view, in the container events (the partitions of organizations never meet it).
    public static string GetEvents(string projectName, string viewName)
    {
        return $"{projectName}.{EventsPartitionInfix}.{viewName}";
    }

    // The webhooks of a project and the cursors of their deliveries, in the container events.
    public static string GetWebhooks(string projectName)
    {
        return $"{projectName}.{WebhooksPartitionSuffix}";
    }

    public static string GetKey(IAnnotation annotation)
    {
        return annotation switch
        {
            IResponsibility responsibility => GetResponsibility(responsibility.ProjectName, responsibility.Name),
            IUsage usage => GetResponsibility(usage.ProjectName, usage.ResponsibilityName),
            IExecution execution => GetResponsibility(execution.ProjectName, execution.ResponsibilityName),
            ISubject subject => GetSubject(subject.ProjectName, subject.Name),
            IContext context => GetSubject(context.ProjectName, context.SubjectName),
            IUnit unit => GetResponsibility(unit.ProjectName, unit.ResponsibilityName),
            IUnitOfExecution unitOfExecution => GetResponsibility(unitOfExecution.ProjectName, unitOfExecution.ResponsibilityName),
            _ => throw new NotSupportedException($"Unknown annotation type: {annotation.GetType().Name}"),
        };
    }

    public static string GetKey(AnnotationKey annotationKey, string projectName)
    {
        return annotationKey.Type switch
        {
            AnnotationType.Responsibility or AnnotationType.Unit or AnnotationType.Usage or AnnotationType.Execution or AnnotationType.UnitOfExecution => GetResponsibility(projectName, annotationKey.ResponsibilityName),
            AnnotationType.Subject or AnnotationType.Context => GetSubject(projectName, annotationKey.SubjectName),
            _ => throw new NotSupportedException($"Unknown annotation type: {annotationKey.Type}"),
        };
    }

    // The full hierarchical keys of the container organizations (/Organization, /PartitionKey).
    public static PartitionKey GetCosmosKey(string organization, IAnnotation annotation)
    {
        return OrganizationKeys.Key(organization, GetKey(annotation));
    }

    public static PartitionKey GetCosmosResponsibility(string organization, string projectName, string responsibilityName)
    {
        return OrganizationKeys.Key(organization, GetResponsibility(projectName, responsibilityName));
    }

    public static PartitionKey GetCosmosSubject(string organization, string projectName, string subjectName)
    {
        return OrganizationKeys.Key(organization, GetSubject(projectName, subjectName));
    }

    public static PartitionKey GetCosmosTemplate(string organization, string projectName)
    {
        return OrganizationKeys.Key(organization, GetTemplate(projectName));
    }

    public static PartitionKey GetCosmosKeyValues(string organization, string projectName, string viewName)
    {
        return OrganizationKeys.Key(organization, GetKeyValues(projectName, viewName));
    }

    public static PartitionKey GetCosmosTransfer(string organization, string projectName)
    {
        return OrganizationKeys.Key(organization, GetTransfer(projectName));
    }
}

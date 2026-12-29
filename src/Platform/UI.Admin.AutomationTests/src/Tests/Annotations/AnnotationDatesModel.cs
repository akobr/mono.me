namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFormTests.AnnotationForm_DisabledAndDates_DriveStatus in AnnotationFormTests.json: the validity
// dates of the subject in days from now (negative: ago), namely the start that schedules it, the end that expires it and a
// start after that end, which is refused, and the filters of the active and of the expired subject.
public sealed record AnnotationDatesModel(
    string Key,
    int StartsInDays,
    int ExpiresInDays,
    int StartsAfterExpiryInDays,
    string ActiveFilter,
    string ExpiredFilter)
{
    public string ActiveFilter { get; } = ModelValue.Require(ActiveFilter, ActiveFilter == $"key:{Key} is:active", "must be the key and is:active");

    public string ExpiredFilter { get; } = ModelValue.Require(
        ExpiredFilter,
        ExpiredFilter == $"key:{Key} is:expired",
        "must be the key and is:expired, or it would match nothing for another reason");
}

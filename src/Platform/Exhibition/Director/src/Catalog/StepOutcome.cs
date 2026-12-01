namespace _42.Platform.Exhibition.Director.Catalog;

// What the platform must answer to the write of a step.
public enum StepOutcome
{
    // The platform takes the write.
    Accepted,

    // The platform answers 409: a schema refuses the value. Such a step has nothing to restore.
    Refused,
}

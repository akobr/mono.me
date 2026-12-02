namespace _42.Platform.Exhibition.Director.Staging;

// The write of a step during a run. Done for a Refused step means that the platform refused it, as it should.
public enum StepState
{
    Pending,
    Sending,
    Done,
    Failed,
}

namespace _42.Platform.Exhibition.Director.Writing;

// Sends one write of the stage to the platform, once. Whether to send it again is the stage's decision.
internal interface IStageWriter
{
    // False when the Director has no endpoint or no credential: nothing can be written.
    bool IsReady { get; }

    // One attempt. It answers every outcome as an attempt and throws only when cancellationToken is cancelled.
    Task<WriteAttempt> SendAsync(PlannedWrite write, CancellationToken cancellationToken);
}

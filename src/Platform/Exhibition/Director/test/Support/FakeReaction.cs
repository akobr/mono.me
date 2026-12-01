namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// What the fake API does with a write in place of taking it.
internal sealed record FakeReaction
{
    // The status to answer; null takes the write as usual.
    public int? Status { get; init; }

    public string? ErrorCode { get; init; }

    public string? Message { get; init; }

    // The write is stored before the status is answered: a 500 with the change committed.
    public bool Commit { get; init; }

    // No answer at all, until the caller gives up.
    public bool Hang { get; init; }

    // The connection is cut without an answer: a network error.
    public bool Abort { get; init; }

    // The write waits for this before it is looked at.
    public Task? Gate { get; init; }

    // An answer that is not JSON, as a proxy in front of the API writes it.
    public string? RawBody { get; init; }

    // The 409 of a schema that refuses the write, with this as its one error. Nothing is stored.
    public string? SchemaError { get; init; }

    public static FakeReaction Fail(int status, string? errorCode = null, string? message = null)
    {
        return new FakeReaction { Status = status, ErrorCode = errorCode, Message = message ?? "The fake API was told to fail." };
    }

    public static FakeReaction CommitThenFail(int status = 500)
    {
        return new FakeReaction { Status = status, Commit = true, Message = "The fake API stored the write and then failed." };
    }

    public static FakeReaction RefuseBySchema(string error)
    {
        return new FakeReaction { SchemaError = error };
    }

    public static FakeReaction NeverAnswer()
    {
        return new FakeReaction { Hang = true };
    }

    public static FakeReaction Disconnect()
    {
        return new FakeReaction { Abort = true };
    }

    public static FakeReaction WaitFor(Task gate)
    {
        return new FakeReaction { Gate = gate };
    }
}

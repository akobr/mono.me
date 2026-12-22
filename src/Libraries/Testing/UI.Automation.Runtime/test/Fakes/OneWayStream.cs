namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A stream that cannot seek, as a body of a server comes: its bytes in reads of at most 4 KiB. With holdAtEnd, a read
// at the end waits until End is called (or its token is cancelled), as an event stream that does not end. It records its
// disposal.
internal sealed class OneWayStream(byte[] bytes, bool holdAtEnd = false) : Stream
{
    private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    // The bytes the stream handed out so far.
    public int BytesRead => Volatile.Read(ref position);

    // Completes when a read waits at the end (holdAtEnd).
    public Task Held => held.Task;

    public bool Disposed { get; private set; }

    public void End()
    {
        ended.TrySetResult();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (position >= bytes.Length)
        {
            if (holdAtEnd)
            {
                held.TrySetResult();
                await ended.Task.WaitAsync(cancellationToken);
            }

            return 0;
        }

        var count = Math.Min(Math.Min(buffer.Length, 4096), bytes.Length - position);
        bytes.AsMemory(position, count).CopyTo(buffer);
        Interlocked.Add(ref position, count);
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }
}

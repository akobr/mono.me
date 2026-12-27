namespace _42.Crumble;

/// <summary>The JSON of an input or an output. It keeps no more than the limit, and only counts the rest.</summary>
internal sealed class PayloadBuffer(long? maxSize) : MemoryStream
{
    /// <summary>Gets how many bytes were written, also those that are not kept.</summary>
    public long Size { get; private set; }

    public bool IsTooLarge => Size > maxSize;

    public BinaryData Content => new(GetBuffer().AsMemory(0, (int)Length));

    // the overload with a span calls this one, because this class is not MemoryStream itself
    public override void Write(byte[] buffer, int offset, int count)
    {
        Size += count;

        if (!IsTooLarge)
        {
            base.Write(buffer, offset, count);
        }
    }
}

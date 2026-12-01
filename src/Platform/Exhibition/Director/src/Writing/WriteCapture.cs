namespace _42.Platform.Exhibition.Director.Writing;

// What the recording handler saw of the write that is on its way. The SDK builds the request itself, so the writer
// cannot hand anything to the handler: both meet here, in the flow of one call.
internal sealed class WriteCapture
{
    private static readonly AsyncLocal<WriteCapture?> Ambient = new();

    public static WriteCapture? Current => Ambient.Value;

    public WriteRequestView? Request { get; set; }

    public int? Status { get; set; }

    public string? Code { get; set; }

    public string? Message { get; set; }

    public long? Version { get; set; }

    public static WriteCapture Begin()
    {
        var capture = new WriteCapture();
        Ambient.Value = capture;
        return capture;
    }

    public static void End()
    {
        Ambient.Value = null;
    }
}

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// A set-up of half a second, which the tests of two classes wait for: it counts its set-ups in the process and attaches
// the name it made.
public sealed class SlowFixture : SharedFixture
{
    public const string SharedKey = "half-second";

    private static int setUps;

    public static int SetUps => Volatile.Read(ref setUps);

    public string? Name { get; private set; }

    protected override async Task SetUpAsync(TestScope scope, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref setUps);
        await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        Name = scope.Data.Slug("sample");
        await scope.AttachTextAsync("set-up.txt", Name, cancellationToken: cancellationToken);
    }
}

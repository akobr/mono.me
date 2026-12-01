using System.Globalization;

using _42.Platform.Exhibition.Director.Staging;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// Run ids that a test and a fixture can name: run-0001, run-0002, ...
internal sealed class SequentialRunIds : IRunIds
{
    private int _last;

    public string Next()
    {
        return string.Create(CultureInfo.InvariantCulture, $"run-{Interlocked.Increment(ref _last):D4}");
    }
}

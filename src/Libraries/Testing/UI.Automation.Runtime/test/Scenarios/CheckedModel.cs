namespace _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios;

// A model whose constructor checks its value and throws for a negative count.
public sealed record CheckedModel
{
    public CheckedModel(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Count = count;
    }

    public int Count { get; }
}

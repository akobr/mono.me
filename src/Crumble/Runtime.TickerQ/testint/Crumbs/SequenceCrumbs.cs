namespace _42.Crumble.Runtime.TickerQ.IntegrationTests;

/// <summary>Crumbs whose input or output is computed while it is read.</summary>
public class SequenceCrumbs
{
    [Crumb]
    public Task<int> Sum(IEnumerable<int> numbers) => Task.FromResult(numbers.Sum());

    [Crumb]
    public IEnumerable<int> Count(int count)
    {
        for (var number = 1; number <= count; number++)
        {
            yield return number;
        }
    }
}

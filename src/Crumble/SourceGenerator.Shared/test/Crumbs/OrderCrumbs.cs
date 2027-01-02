namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>Crumbs with each form of a method: with and without an input and an output, with and without a task.</summary>
public class OrderCrumbs(OrderLog log)
{
    [Crumb]
    public async Task<string> Describe(Order order)
    {
        await Task.Yield();
        log.Add(order);
        return order.ToString();
    }

    [Crumb]
    public int Count() => log.Orders.Count;

    [Crumb]
    public void Forget() => log.Clear();

    [Crumb]
    public Task Fail(string reason) => Task.FromException(new InvalidOperationException(reason));
}

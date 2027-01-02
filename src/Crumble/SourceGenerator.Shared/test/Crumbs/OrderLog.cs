using System.Collections.Concurrent;

namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>The orders that the crumbs of a test got.</summary>
public sealed class OrderLog
{
    private readonly ConcurrentQueue<Order> _orders = new();

    public IReadOnlyCollection<Order> Orders => _orders;

    public void Add(Order order) => _orders.Enqueue(order);

    public void Clear() => _orders.Clear();
}

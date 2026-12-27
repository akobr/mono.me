using System.Collections.Concurrent;

namespace _42.Crumble.Journal.AzureStorageTables.IntegrationTests;

/// <summary>A crumb that a message starts, and one that it calls.</summary>
public class OrderCrumbs(IOrderCrumbsExecutor executor, ICrumbExecutionContextProvider contextProvider)
{
    /// <summary>The context keys and volumes that <see cref="Pack"/> ran under, by the id of the order.</summary>
    public static readonly ConcurrentQueue<(string OrderId, string? ContextKey, string VolumeKey)> Packed = new();

    [Crumb]
    [MessageEvent(QueueKey = "orders")]
    public Task Receive(string orderId) => executor.Pack(new Order(orderId, [1, 2]));

    [Crumb]
    public string Pack(Order order)
    {
        Packed.Enqueue((order.Id, contextProvider.ContextKey, contextProvider.GetExecutionContext().GetVolumeKey()));
        return $"{order.Id} with {order.Items.Count} items";
    }
}

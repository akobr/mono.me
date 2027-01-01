namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

public class OrderCrumbs
{
    [Crumb]
    public Task<int> Quantity(Order order) => Task.FromResult(order.Quantity);

    [Crumb]
    public List<Order> Twice(Order order) => [order, order];

    [Crumb]
    public ValueTask<Order> Echo(Order order) => ValueTask.FromResult(order);

    [Crumb]
    public OrderStatus? Next(OrderStatus status) => status == OrderStatus.Open ? OrderStatus.Closed : null;

    [Crumb]
    public string Read(MessageModel message) => message.MessageText;

    [Crumb]
    public MessageModel[] Unpack(MessageEnvelope envelope) => [envelope.First, .. envelope.Others];
}

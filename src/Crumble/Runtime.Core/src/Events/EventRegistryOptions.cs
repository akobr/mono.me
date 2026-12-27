namespace _42.Crumble;

public class EventRegistryOptions : IEventRegister
{
    public IEventRegister RegisterEvent<TEvent, TInput>(EventModel<TEvent, TInput> model)
        where TEvent : EventAttribute
    {
        var eventType = typeof(TEvent);
        var inputType = typeof(TInput);

        if (!Events.TryGetValue(eventType, out var byEventType))
        {
            byEventType = new();
            Events.Add(eventType, byEventType);
        }

        if (!byEventType.TryGetValue(inputType, out var byInputType))
        {
            byInputType = [];
            byEventType.Add(inputType, byInputType);
        }

        // AddCrumbs() may run twice for one library, as for the crumbs themselves
        if (!byInputType.Contains(model))
        {
            byInputType.Add(model);
        }

        return this;
    }

    internal Dictionary<Type, Dictionary<Type, List<object>>> Events { get; } = new();
}

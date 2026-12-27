using Microsoft.Extensions.Options;

namespace _42.Crumble;

public class EventRegistry(IOptions<EventRegistryOptions> options) : IEventRegistry
{
    private readonly EventRegistryOptions _registry = options.Value;

    public IEventRegister RegisterEvent<TEvent, TInput>(EventModel<TEvent, TInput> model)
        where TEvent : EventAttribute
    {
        _registry.RegisterEvent(model);
        return this;
    }

    public IEnumerable<EventModel<TEvent, TInput>> GetEvents<TEvent, TInput>()
        where TEvent : EventAttribute
    {
        if (!_registry.Events.TryGetValue(typeof(TEvent), out var byEventType)
            || !byEventType.TryGetValue(typeof(TInput), out var byInputType))
        {
            return [];
        }

        return byInputType.Cast<EventModel<TEvent, TInput>>();
    }
}

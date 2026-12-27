namespace _42.Crumble;

public interface IEventRegistry : IEventRegister
{
    IEnumerable<EventModel<TEvent, TInput>> GetEvents<TEvent, TInput>()
        where TEvent : EventAttribute;
}

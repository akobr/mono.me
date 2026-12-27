namespace _42.Crumble;

public interface IEventRegister
{
    IEventRegister RegisterEvent<TEvent, TInput>(EventModel<TEvent, TInput> model)
        where TEvent : EventAttribute;
}

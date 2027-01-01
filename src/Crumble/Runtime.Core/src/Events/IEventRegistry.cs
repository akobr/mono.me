namespace _42.Crumble;

/// <summary>
/// The events of the crumbs on this host, for an event implementation with a scheduler or a polling of its own. They are
/// registered with <see cref="EventRegistryOptions"/> before the host starts, as the generated <c>AddCrumbs()</c> does.
/// </summary>
public interface IEventRegistry
{
    /// <summary>Gives the events of one kind and one type of input, in the order in which they were registered.</summary>
    IEnumerable<EventModel<TEvent, TInput>> GetEvents<TEvent, TInput>()
        where TEvent : EventAttribute;
}

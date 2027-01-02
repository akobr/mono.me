namespace _42.Crumble;

/// <summary>
/// What starts a crumb besides a call. A crumb can have several events, also of different kinds when its input fits all of
/// them. An event can run its crumb more than once, also after a success, so the crumb must cope with that.
/// </summary>
public abstract class EventAttribute : Attribute
{
    // no member
}

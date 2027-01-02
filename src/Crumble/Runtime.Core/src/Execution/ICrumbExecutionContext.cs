namespace _42.Crumble;

/// <summary>What a run of a crumb knows about itself, and gives to the crumbs that it calls.</summary>
public interface ICrumbExecutionContext
{
    /// <summary>The id of this run, as the log and the journal write it. It is never the one of another run.</summary>
    /// <remarks>
    /// It is a GUID of version 7, as <see cref="Guid.CreateVersion7()"/> makes it, because a journal finds a run by the day
    /// in its id.
    /// </remarks>
    Guid Id { get; }

    /// <summary>The key that a chain of crumbs runs under. A called crumb gets the one of its caller.</summary>
    string ContextKey { get; }

    /// <summary>A called crumb gets a copy, as the flags are when it is called.</summary>
    ISet<string> Flags { get; }

    /// <summary>A called crumb gets a copy, as the properties are when it is called.</summary>
    /// <remarks>
    /// A <see cref="string"/>, a <see cref="bool"/>, a number, a <see cref="Guid"/>, a <see cref="DateTime"/> and a
    /// <see cref="DateTimeOffset"/> reach the called crumb with their type on each host. Other values depend on the host: on
    /// Orleans they need to be something that it can copy and serialize.
    /// </remarks>
    IDictionary<string, object> Properties { get; }
}

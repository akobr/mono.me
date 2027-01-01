namespace _42.Crumble;

/// <summary>A message of a queue, as a crumb with <see cref="MessageEventAttribute"/> gets it.</summary>
public sealed record class MessageModel
{
    /// <summary>The id of the message in its queue.</summary>
    public required string MessageId { get; init; }

    /// <summary>The content of the message.</summary>
    public required string MessageText { get; init; }
}

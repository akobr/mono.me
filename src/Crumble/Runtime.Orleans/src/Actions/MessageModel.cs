using Orleans;

namespace _42.Crumble;

[GenerateSerializer]
public record class MessageModel
{
    /// <summary>
    /// The Id of the Message.
    /// </summary>
    [Id(0)]
    public required string MessageId { get; init; }

    /// <summary>
    /// The content of the Message.
    /// </summary>
    [Id(1)]
    public required string MessageText { get; init; }
}

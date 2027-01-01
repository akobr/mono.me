using Orleans;

namespace _42.Crumble;

[RegisterConverter]
internal sealed class MessageModelConverter : IConverter<MessageModel, MessageModelSurrogate>
{
    public MessageModel ConvertFromSurrogate(in MessageModelSurrogate surrogate) => new()
    {
        MessageId = surrogate.MessageId,
        MessageText = surrogate.MessageText,
    };

    public MessageModelSurrogate ConvertToSurrogate(in MessageModel value) => new()
    {
        MessageId = value.MessageId,
        MessageText = value.MessageText,
    };
}

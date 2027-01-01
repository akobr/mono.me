using Orleans;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

[GenerateSerializer]
public record class MessageEnvelope([property: Id(0)] MessageModel First, [property: Id(1)] List<MessageModel> Others);

using Orleans;

namespace _42.Crumble;

/// <summary>
/// How Orleans copies and sends a <see cref="MessageModel"/>, which has no attribute of Orleans, because crumbs on any host
/// take it.
/// </summary>
[GenerateSerializer]
internal struct MessageModelSurrogate
{
    [Id(0)]
    public string MessageId;

    [Id(1)]
    public string MessageText;
}

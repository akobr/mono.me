namespace _42.Crumble;

[GenerateSerializer]
internal sealed class MessageProgress
{
    [Id(0)]
    public string[]? CrumbsLeft { get; set; }
}

namespace _42.Crumble;

[AttributeUsage(AttributeTargets.All, Inherited = false, AllowMultiple = true)]
public sealed class MessageEventAttribute : EventAttribute
{
    public string? QueueKey { get; set; }

    public string? MessageFilter { get; set; }
}

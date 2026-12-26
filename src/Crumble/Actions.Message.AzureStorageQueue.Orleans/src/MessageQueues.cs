using System.Text.RegularExpressions;

namespace _42.Crumble;

/// <summary>The queues that crumbs listen to, and their names in Azure Storage.</summary>
internal static partial class MessageQueues
{
    /// <summary>The queue of a <see cref="MessageActionAttribute"/> that names none.</summary>
    public const string DefaultKey = "messages";

    private const string PoisonSuffix = "-poison";

    // Azure allows 3 to 63 characters, and the poison queue needs its suffix
    private const int MinKeyLength = 3;
    private const int MaxKeyLength = 63 - 7;

    /// <summary>The crumbs of each queue. A crumb that names a queue twice is there once.</summary>
    public static IEnumerable<IGrouping<string, ActionModel<MessageActionAttribute, MessageModel>>> GetMessageReceivers(this IActionRegistry registry)
    {
        return registry
            .GetActions<MessageActionAttribute, MessageModel>()
            .DistinctBy(static receiver => (GetKey(receiver), receiver.CrumbKey))
            .GroupBy(GetKey);
    }

    public static string GetPoisonQueue(string queueKey) => queueKey + PoisonSuffix;

    public static void ThrowIfNotQueueName(string queueKey, string crumbKey)
    {
        if (queueKey.Length is < MinKeyLength or > MaxKeyLength || !QueueName().IsMatch(queueKey))
        {
            throw new InvalidOperationException(
                $"The crumb '{crumbKey}' listens to the queue '{queueKey}', which cannot be the name of an Azure Storage queue: "
                + $"it needs {MinKeyLength} to {MaxKeyLength} lower-case letters, digits and single hyphens between them.");
        }
    }

    private static string GetKey(ActionModel<MessageActionAttribute, MessageModel> receiver) => receiver.Action.QueueKey ?? DefaultKey;

    [GeneratedRegex(@"\A[a-z0-9]+(-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex QueueName();
}

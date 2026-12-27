namespace _42.Crumble;

/// <summary>
/// Remembers which crumbs have not succeeded yet for one message, so that the next delivery runs only those. The key is
/// the key of the queue and the id of the message.
/// </summary>
internal interface IMessageProgressGrain : IGrainWithStringKey
{
    /// <summary>The keys of the crumbs that are left, or null for a message that nothing was saved for.</summary>
    Task<string[]?> GetCrumbsLeft();

    Task SaveCrumbsLeft(string[] crumbKeys);

    Task Clear();
}

namespace _42.Crumble;

/// <summary>
/// Remembers which crumbs have not succeeded yet for a message, so that the next delivery runs only those. Each host has a
/// place of its own for it. The key is <c>{queue key}:{message id}</c>.
/// </summary>
internal interface IMessageProgress
{
    /// <summary>The keys of the crumbs that are left, or null for a message that nothing was saved for.</summary>
    Task<string[]?> GetCrumbsLeft(string key);

    Task SaveCrumbsLeft(string key, string[] crumbKeys);

    Task Clear(string key);
}

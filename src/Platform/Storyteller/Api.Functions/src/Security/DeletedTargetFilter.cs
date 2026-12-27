using HttpRequestData = Microsoft.Azure.Functions.Worker.Http.HttpRequestData;

namespace _42.Platform.Storyteller.Api.Security;

// The caller's own account as the routes answer it (GET v1/access/account, the join of the exhibition, the acceptance of
// an invitation or of the agreements): without the access points that are deleted, by their own stamp or by their
// organization's. The store keeps the entries until the purge, so a member is told that a target was deleted rather than
// refused (spec 424-390 D6), while every list and switcher of a client forgets it at once.
internal static class DeletedTargetFilter
{
    public static async Task<Account> WithoutDeletedTargetsAsync(this HttpRequestData request, Account account)
    {
        if (account.AccessMap.Count == 0)
        {
            return account;
        }

        var deleted = await request.GetDeletionStateReader().GetDeletedKeysAsync(account.AccessMap.Keys, request.FunctionContext.CancellationToken);

        if (deleted.Count == 0)
        {
            return account;
        }

        var accessMap = account.AccessMap
            .Where(entry => !deleted.Contains(entry.Key))
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        return account with { AccessMap = accessMap };
    }
}

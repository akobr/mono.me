using System.Reflection;

using _42.Platform.Storyteller.Accessing;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The access service of the lifecycle routes: the account of TestRequests.UserId with the given access map, read by
// GetAccountAsync (the Owner check of an access point) and GetAccountRoleAsync (the role on a project); every other
// member is past the role check and must not be called.
internal class MapAccess : DispatchProxy
{
    private IReadOnlyDictionary<string, AccountRole> _map = new Dictionary<string, AccountRole>();

    public int AccountReads { get; private set; }

    public static (IAccessService Access, MapAccess Reads) Create(IReadOnlyDictionary<string, AccountRole> map)
    {
        var access = DispatchProxy.Create<IAccessService, MapAccess>();
        var proxy = (MapAccess)(object)access;
        proxy._map = map;
        return (access, proxy);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        switch (targetMethod!.Name)
        {
            case nameof(IAccessService.GetAccountAsync):
                AccountReads++;
                return Task.FromResult<Account?>((string)args![0]! == TestRequests.UserId
                    ? new Account { Id = TestRequests.UserId, UserName = "ada@example.com", Name = "Ada", AccessMap = _map }
                    : null);
            case nameof(IAccessService.GetAccountRoleAsync):
                AccountReads++;
                return Task.FromResult((string)args![0]! == TestRequests.UserId ? _map.GetValueOrDefault((string)args[1]!, AccountRole.None) : AccountRole.None);
            default:
                throw new InvalidOperationException($"{targetMethod.Name} must not be called.");
        }
    }
}

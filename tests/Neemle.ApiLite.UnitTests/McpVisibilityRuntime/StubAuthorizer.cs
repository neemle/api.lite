namespace Neemle.ApiLite.Tests;

internal sealed class StubAuthorizer(Func<string, string, Task<bool>> decide) : IAuthorizer
{
    private readonly List<string> asked = [];

    internal string[] Asked
    {
        get
        {
            lock (asked) return [.. asked];
        }
    }

    internal static StubAuthorizer Granting => new(
        (user, permission) => Task.FromResult(user == VisibilityHost.Granted && permission == VisibilityHost.Needed));

    internal static StubAuthorizer Throwing(Exception failure) => new((_, _) => throw failure);

    public Task<bool> HasPermissionAsync(string userId, string permission)
    {
        lock (asked) asked.Add(permission);
        return decide(userId, permission);
    }
}

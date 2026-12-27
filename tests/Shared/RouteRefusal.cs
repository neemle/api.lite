namespace Neemle.ApiLite.Tests;

internal static class RouteRefusal
{
    internal static string Body(string name, string type) =>
        "{\"error\":\"route parameter '" + name + "' must be a valid " + type + "\"}";
}

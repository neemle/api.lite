namespace Neemle.ApiLite;

internal readonly record struct McpAnswered(string Body, string Scope = McpCacheScope.PerCaller);

namespace Neemle.ApiLite;

internal sealed class McpProgressNone : IMcpProgress
{
    internal static McpProgressNone Instance { get; } = new();

    public Task ReportAsync(double progress, double? total = null, string? message = null) => Task.CompletedTask;
}

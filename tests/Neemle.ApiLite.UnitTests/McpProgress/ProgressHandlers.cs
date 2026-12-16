namespace Neemle.ApiLite.Tests;

internal static class ProgressHandlers
{
    internal static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    internal static Func<McpToolInvocation, Task<string>> Reports(ManualTimeProvider time, params double[] values) =>
        async call =>
        {
            foreach (var value in values)
            {
                await call.Progress.ReportAsync(value, 3, "step " + value);
                time.Advance(Step);
            }

            return McpWire.ToolText(call.RpcId, "done");
        };

    internal static Func<McpToolInvocation, Task<string>> Silent() =>
        call => Task.FromResult(McpWire.ToolText(call.RpcId, "done"));
}

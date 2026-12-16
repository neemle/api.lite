namespace Neemle.ApiLite;

public interface IMcpProgress
{
    Task ReportAsync(double progress, double? total = null, string? message = null);
}

using System.Runtime.ExceptionServices;
using Xunit.Sdk;

namespace Neemle.ApiLite.Tests;

internal static class ValidationWatchdog
{
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    internal static T RunWithWatchdog<T>(Func<T> work, TimeSpan? limit = null)
    {
        var bound = limit ?? Limit;
        T? result = default;
        Exception? failure = null;
        var worker = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception thrown)
            {
                failure = thrown;
            }
        })
        {
            IsBackground = true,
            Name = "validation-watchdog",
        };
        worker.Start();
        if (!worker.Join(bound))
            throw new XunitException(
                $"no end within {bound.TotalSeconds} s: a walk that never ends; its thread is abandoned");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }
}

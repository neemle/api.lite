using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite.Tests;

internal sealed class PatQueryLogCapture : ILoggerProvider
{
    private readonly List<(string Category, string Line)> lines = [];
    private readonly object gate = new();

    internal string NotFramework
    {
        get
        {
            lock (gate)
            {
                return string.Join('\n', lines.Where(l => !Framework(l.Category)).Select(l => l.Line));
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);

    public void Dispose()
    {
    }

    private static bool Framework(string category) =>
        category.StartsWith("Microsoft.", StringComparison.Ordinal)
        || category.StartsWith("System.", StringComparison.Ordinal);

    private void Add(string category, string line)
    {
        lock (gate)
        {
            lines.Add((category, category + " " + line));
        }
    }

    private sealed class Capture(PatQueryLogCapture owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            owner.Add(category, state.ToString() ?? string.Empty);
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            owner.Add(category, formatter(state, exception) + " " + exception);
        }
    }
}

using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite.Tests;

internal sealed class PatLogCapture : ILoggerProvider
{
    private readonly List<string> lines = [];
    private readonly object gate = new();

    internal string All
    {
        get
        {
            lock (gate)
            {
                return string.Join('\n', lines);
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);

    public void Dispose()
    {
    }

    private void Add(string line)
    {
        lock (gate)
        {
            lines.Add(line);
        }
    }

    private sealed class Capture(PatLogCapture owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            owner.Add(category + " " + formatter(state, exception) + " " + exception);
        }
    }
}

using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite.Tests;

// Every line a host logs, kept to be searched. With scopes on, what a scope states is a line too.
internal sealed class PatLogCapture(bool scopes = true) : ILoggerProvider
{
    private readonly List<(string Category, string Line)> lines = [];
    private readonly object gate = new();

    internal string All => Joined(_ => true, l => l.Category + " " + l.Line);

    internal string NotFramework => Joined(category => !Framework(category), l => l.Category + " " + l.Line);

    // The lines without their categories.
    internal string Messages => Joined(_ => true, l => l.Line);

    public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);

    public void Dispose()
    {
    }

    private static bool Framework(string category) =>
        category.StartsWith("Microsoft.", StringComparison.Ordinal)
        || category.StartsWith("System.", StringComparison.Ordinal);

    private string Joined(Func<string, bool> keep, Func<(string Category, string Line), string> written)
    {
        lock (gate)
        {
            return string.Join('\n', lines.Where(l => keep(l.Category)).Select(written));
        }
    }

    private void Add(string category, string line)
    {
        lock (gate)
        {
            lines.Add((category, line));
        }
    }

    private void Scoped(string category, string? state)
    {
        if (scopes) Add(category, state ?? string.Empty);
    }

    private sealed class Capture(PatLogCapture owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            owner.Scoped(category, state.ToString());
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

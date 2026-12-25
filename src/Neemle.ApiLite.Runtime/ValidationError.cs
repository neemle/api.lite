using System.Collections.Generic;

namespace Neemle.ApiLite;

// One broken rule of a request body in list mode (APIL-126): the wire name of the field, the stable code of the rule and
// the text the first-error mode would answer with.
public sealed record ValidationError(string Field, string Code, string Message);

// What the generated Collect methods write into. It holds at most Cap errors, so a hostile body cannot make the answer
// grow without bound; Truncated says that at least one error was dropped.
public sealed class ValidationErrorSink
{
    public const int Cap = 100;

    private readonly List<ValidationError> _errors = new();

    public int Count => _errors.Count;

    public bool Truncated { get; private set; }

    public IReadOnlyList<ValidationError> Errors => _errors;

    public void Add(string field, string code, string message)
    {
        if (_errors.Count >= Cap)
        {
            Truncated = true;
            return;
        }

        _errors.Add(new ValidationError(field, code, message));
    }
}

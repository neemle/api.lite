using System.Collections.Generic;
using System.Globalization;
using System.Text;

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

    // The nested members Collect is inside of, outermost first; an index of -1 is a member that is no element. The
    // entries are values, so walking a long collection builds no text until an error names a field.
    private readonly List<(string Member, int Index)> _path = new();

    public ValidationErrorSink() => Errors = _errors.AsReadOnly();

    public int Count => _errors.Count;

    public bool Truncated { get; private set; }

    // What was added, as it grows: a view that cannot be cast back to a list and changed.
    public IReadOnlyList<ValidationError> Errors { get; }

    // Called by the generated Collect around a [Valid] member, and around each element of one.
    public void Enter(string member) => _path.Add((member, -1));

    public void Enter(string member, int index)
    {
        _path.Add((member, index));
        _ = Path(member);
    }

    public void Leave() => _path.RemoveAt(_path.Count - 1);

    // The wire path of a member where the walk stands: items[2].name.
    public string Path(string wire)
    {
        if (_path.Count == 0) return wire;
        var text = new StringBuilder();
        foreach (var (member, index) in _path)
        {
            text.Append(member);
            if (index >= 0) text.Append('[').Append(index.ToString(CultureInfo.InvariantCulture)).Append(']');
            text.Append('.');
        }

        return text.Append(wire).ToString();
    }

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

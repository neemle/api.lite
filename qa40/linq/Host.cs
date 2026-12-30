using Neemle.ApiLite;
using Neemle.ApiLite.Validation;

namespace Wire;

public sealed record Row(int A);
public sealed record Put([property: MaxLength(3)] string Tag, IReadOnlyList<int> Values);

[ApiController] public sealed class Things
{
    [Get("g")] public Task<Outcome<Row>> Read(IReadOnlyList<string> names) =>
        Task.FromResult(Outcome<Row>.Ok(new Row(names.Where(n => n.Length > 1).Select(n => n.Length).Sum())));
    [Post("x")] public Task<Outcome<Row>> Save(Put put) =>
        Task.FromResult(Outcome<Row>.Ok(new Row(put.Values.Where(v => v > 0).Sum())));
}

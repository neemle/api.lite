using Neemle.ApiLite;
using Neemle.ApiLite.Validation;

namespace PackConsumer.Validated;

// Consumer V (PackCheck): every validation attribute on a REST body, and a tool with a checked body shape, built from
// the packed package in the compiler and by the pre-compile runner.

public static class Rules
{
    public static bool Even(int value) => value % 2 == 0;

    public static string? NoSpace(string? value) => value is null || !value.Contains(' ') ? null : "no spaces";
}

public sealed record Line([property: Required] string? Sku = null);

public sealed record Holder([property: Required] string? Name = null);

public sealed record Form(
    [property: Required(ErrorMessage = "Give {Name}", Code = "need")] string? Title = null,
    [property: Email] string? Mail = null,
    [property: MinLength(2)] string? Short = null,
    [property: MaxLength(3)] string? Long = null,
    [property: Minimum(0, Exclusive = true), Maximum(10)] int? Count = null,
    [property: Pattern("^x+$")] string? Tag = null,
    [property: OneOf("a", "b")] string? Kind = null,
    [property: Url] string? Site = null,
    [property: MinItems(1), MaxItems(2)] List<string>? Items = null,
    [property: Valid] Holder? Owner = null,
    [property: Valid] List<Line>? Lines = null,
    [property: Check(typeof(Rules), nameof(Rules.Even))] int Number = 0,
    [property: Check(typeof(Rules), nameof(Rules.NoSpace))] string? Note = null,
    [property: MinLength(2, ErrorMessage = "{Field} is short", Code = "nick")] Optional<string> Nick = default);

public sealed record Stored(string Result);

public sealed record Small(
    [property: Required, MaxLength(3)] string? Name = null, [property: Valid] List<Line>? Lines = null);

public static class StoredView
{
    public static string Render(Stored stored) => stored.Result;
}

[ApiController("validated")]
public sealed class ValidatedController
{
    [Post("form")]
    public Task<Outcome<Stored>> Keep(Form body) => Task.FromResult(Outcome<Stored>.Ok(new Stored("kept")));

    [McpTool("validated.put", Description = "put", Mask = "Refused", View = typeof(StoredView))]
    public Task<Outcome<Stored>> Put(Small body) => Task.FromResult(Outcome<Stored>.Ok(new Stored("put")));
}

[McpToolHost]
public partial class ValidatedHost : McpHost;

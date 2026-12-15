using Neemle.ApiLite;
using Neemle.ApiLite.Validation;

namespace AotPatternProbe;

public sealed record CodeBody(
    [property: Required, Pattern(@"^[A-Z]{3}-\d{4}$")] string Code,
    [property: Pattern(@"^[a-z]+(-[a-z]+)*$", ErrorMessage = "Reference takes lower-case words joined by dashes")]
    string? Reference = null);

[ApiController("codes")]
public class CodesController
{
    [Post("")]
    public Task<Outcome<CodeBody>> Check(CodeBody body) => Task.FromResult(Outcome<CodeBody>.Ok(body));
}

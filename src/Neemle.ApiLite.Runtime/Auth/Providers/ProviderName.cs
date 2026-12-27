#if APILITE_GENERATOR
namespace Neemle.ApiLite.Generator;
#else
namespace Neemle.ApiLite;
#endif

// What a provider name is and how a list of names is written. The generator compiles this file too, so a list it accepts
// in [Authorize(Scheme = ...)] is one the runtime reads the same way.
internal static class ProviderName
{
    internal static bool IsValid(string? name) =>
        !string.IsNullOrEmpty(name)
        && System.Linq.Enumerable.All(name, c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    // Split on ',' with nothing trimmed.
    internal static string[] Split(string list) => list.Split(',');
}

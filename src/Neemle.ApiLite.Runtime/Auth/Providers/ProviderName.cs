namespace Neemle.ApiLite;

internal static class ProviderName
{
    internal static bool IsValid(string? name) =>
        !string.IsNullOrEmpty(name) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
}

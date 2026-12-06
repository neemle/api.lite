namespace Neemle.ApiLite.Generator;

// The one rule that turns a member name into its camelCase wire name.
internal static class Casing
{
    internal static string Camel(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
}

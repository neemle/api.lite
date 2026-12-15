namespace Neemle.ApiLite.Generator;

internal sealed record MethodResolution(string? Problem, EquatableArray<string> Args)
{
    internal static MethodResolution Refused(CheckRefusal refusal) => new(refusal.Text, []);
}

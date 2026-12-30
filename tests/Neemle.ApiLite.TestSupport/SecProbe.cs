using System.Reflection;

namespace Neemle.ApiLite.Tests;

// The independent "the action ran" probe of the [SEC] suites. A fixture declares a public static class Marker with a
// public static int Calls and its actions increment it, so a test that says "the action did not run" reads the action's
// own counter and not the response text, which a refusal would have overwritten anyway.
internal static class SecProbe
{
    internal static int Calls(Assembly generated) =>
        Field(generated) is { DeclaringType: { } marker } ? marker.RunCount() : -1;

    internal static void Reset(Assembly generated) => Field(generated)?.SetValue(null, 0);

    private static FieldInfo? Field(Assembly generated) =>
        generated.GetTypes().SingleOrDefault(t => t.Name == "Marker")?.GetField("Calls");
}

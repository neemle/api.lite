using System.Reflection;

namespace Neemle.ApiLite.Tests;

// The static int a loaded fixture counts its runs in, read and reset by reflection.
internal static class FixtureCounter
{
    internal static int RunCount(this Type holder, string field = "Calls") =>
        (int)holder.GetField(field)!.GetValue(null)!;

    internal static int RunCount(this Assembly fixture, string type, string field = "Calls") =>
        fixture.GetType(type)!.RunCount(field);

    internal static void ResetRunCount(this Type holder, string field = "Calls") =>
        holder.GetField(field)!.SetValue(null, 0);

    internal static void ResetRunCount(this Assembly fixture, string type, string field = "Calls") =>
        fixture.GetType(type)!.ResetRunCount(field);
}

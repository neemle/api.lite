namespace Neemle.ApiLite.Generator;

internal sealed record CheckRefusal(string Why, string Remedy)
{
    internal string Text => Why + ". " + Remedy + ".";
}

namespace Neemle.ApiLite.Tests;

public enum Surface { Rest, Mcp }

public enum Kind { Gate, Permission, Authorize, CurrentUser, Access }

public enum Declarer { Host, Library, Third, Nobody }

public enum Spot
{
    Served, Virtual, Abstract, Interface, Below, Return, Type, BaseType, InterfaceType, Deriving, Constructor,
    Assembly, Module, Unrelated, BodyType, BodyMember, BodyProperty, BodyInterface,
}

internal sealed record PlacementCell(
    Surface Surface, bool InLibrary, Kind Kind, Declarer Declarer, Spot Spot, bool Plain = false)
{
    public override string ToString() =>
        $"{Surface} {(InLibrary ? "library" : "host")} member, {Kind} at {Spot}"
        + (Kind == Kind.Gate ? $" declared by {Declarer}" : "") + (!Plain ? "" : InLibrary ? ", library built without generators" : ", base in a library");
}

namespace Neemle.ApiLite.Tests;

public enum Surface { Rest, Mcp }

public enum Kind { Gate, Permission, Authorize, CurrentUser, Access }

public enum Declarer { Host, Library, Third, Nobody }

public enum Spot
{
    Served, Virtual, Abstract, Interface, Below, Return, Type, BaseType, InterfaceType, Deriving, Constructor,
    Assembly, Module, Unrelated, BodyType, BodyMember, BodyProperty, BodyInterface,
}

public enum Home { Host, HostOverLibraryBase, Library, PlainLibrary }

internal sealed record PlacementCell(Surface Surface, Home Home, Kind Kind, Declarer Declarer, Spot Spot)
{
    internal bool InLibrary => Home is Home.Library or Home.PlainLibrary;

    public override string ToString() =>
        $"{Surface} {(InLibrary ? "library" : "host")} member, {Kind} at {Spot}"
        + (Kind == Kind.Gate ? $" declared by {Declarer}" : "") + Home switch
        {
            Home.PlainLibrary => ", library built without generators",
            Home.HostOverLibraryBase => ", base in a library",
            _ => "",
        };
}

using System.Reflection;

namespace Neemle.ApiLite.Tests;

internal abstract class GateRigBase : IGateRig
{
    internal static readonly Guid CallerId = Guid.Parse(HostSource.Caller);

    protected GateRigBase(GateBuild build)
    {
        Build = build;
        Access = Activator.CreateInstance(build.Type(build.Shape.Access))!;
        AuditHost = Activator.CreateInstance(build.Type(build.Shape.Audit))!;
    }

    public abstract string Surface { get; }

    public HostShape Shape => Build.Shape;

    public List<string> Calls => Read(Access, "Calls");

    public List<string> Audit => Read(AuditHost, "Rows");

    protected GateBuild Build { get; }

    protected object Access { get; }

    protected object AuditHost { get; }

    public void Set(string property, object? value) =>
        Access.GetType().GetProperty(property)!.SetValue(Access, value);

    public abstract GateReply Call(string op, string? id = null, string? item = null, bool anonymous = false);

    protected string Token(string op) => op switch
    {
        "root" or "rootgate" or "rootperm" or "perm" => Shape.Root,
        "note" or "noteperm" => "noteId",
        "child" or "childgate" or "childperm" => Shape.Child,
        "keyed" or "keyperm" => Shape.KeyToken,
        _ => "",
    };

    protected string Describe(Microsoft.AspNetCore.Http.HttpContext? context)
    {
        if (context is null) return "";
        var facts = Build.Type(Shape.Facts).GetMethod("Of")!.Invoke(null, [context])!;
        return (string)facts.GetType().GetMethod("Describe")!.Invoke(facts, null)!;
    }

    private static List<string> Read(object target, string property) =>
        (List<string>)target.GetType().GetProperty(property)!.GetValue(target)!;
}

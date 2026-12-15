using System.Text;

namespace Neemle.ApiLite.Tests;

internal sealed class PlacementSource(PlacementCell cell)
{
    internal const string Route = "{tenantId}/x";

    private const string Bound = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"target\")] ";

    private const string Classified = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ";

    private const string Unscoped = "[McpAccess(McpAccessClass.Unscoped, Reason = \"open\")] ";

    private string Attribute => cell.Kind switch
    {
        Kind.Gate => "[K.Keep] ",
        Kind.Permission => "[RequirePermission(\"p\")] ",
        Kind.Authorize => "[Authorize] ",
        Kind.CurrentUser => "[CurrentUser] ",
        _ => Bound,
    };

    private string Named => cell.Kind switch
    {
        Kind.Gate or Kind.Permission => "Guid tenantId",
        Kind.Access => "Guid target",
        _ => "string? note",
    };

    private bool Current => cell.Kind == Kind.CurrentUser;

    private bool Body => cell.Spot >= Spot.BodyType;

    private bool Overriding => cell.Spot is Spot.Virtual or Spot.Abstract;

    private string At(Spot spot) => cell.Spot == spot ? Attribute : "";

    private string OnMethod(Spot spot) => Current ? "" : At(spot);

    private string OnParameter(Spot spot) => Current ? At(spot) : "";

    private string Parameters(Spot spot) =>
        (Current ? OnParameter(spot) + "Guid userId" : Named)
        + (Body ? ", Body body" : "");

    private string ServedParameters => Parameters(Spot.Served);

    private string Return => cell.Surface == Surface.Rest ? "Task<IResult>" : "Task<Outcome<Thing>>";

    private string Ran => Current ? "\"ran:\" + userId" : "\"ran\"";

    private string Result => cell.Surface == Surface.Rest
        ? $"Task.FromResult(Results.Text({Ran}))"
        : $"Task.FromResult(Outcome<Thing>.Ok(new Thing({Ran})))";

    private string Signature(string name, string parameters, string modifier = "") =>
        $"public {modifier} {Return} {name}({parameters})";

    internal string Attributes =>
        (cell.Spot == Spot.Assembly ? "[assembly: " + Attribute.Trim()[1..] + "\n" : "")
        + (cell.Spot == Spot.Module ? "[module: " + Attribute.Trim()[1..] + "\n" : "");

    internal string Bases
    {
        get
        {
            var text = new StringBuilder();
            var parameters = Parameters(cell.Spot);
            if (cell.Spot == Spot.Virtual)
                text.AppendLine($"public class B {{ {OnMethod(Spot.Virtual)}{Signature("Run", parameters, "virtual")} "
                    + $"=> {Result}; }}");
            if (cell.Spot == Spot.Abstract)
                text.AppendLine($"public abstract class B {{ {OnMethod(Spot.Abstract)}"
                    + $"{Signature("Run", parameters, "abstract")}; }}");
            if (cell.Spot == Spot.Interface)
                text.AppendLine($"public interface IR {{ {OnMethod(Spot.Interface)}{Return} Run({parameters}); }}");
            if (cell.Spot == Spot.BaseType) text.AppendLine(At(Spot.BaseType) + "public class B { }");
            if (cell.Spot == Spot.InterfaceType) text.AppendLine(At(Spot.InterfaceType) + "public interface IR { }");
            return text.ToString();
        }
    }

    private string Inherits => cell.Spot switch
    {
        Spot.Virtual or Spot.Abstract or Spot.BaseType => " : B",
        Spot.Interface or Spot.InterfaceType => " : IR",
        _ => "",
    };

    private string Served
    {
        get
        {
            var authorize = cell.Kind == Kind.Authorize ? "" : "[Authorize] ";
            var own = cell.Spot == Spot.Served && !Current ? Attribute : "";
            var verb = cell.Surface == Surface.Rest ? Verb : Tool;
            var returned = cell.Spot == Spot.Return ? "[return: " + Attribute.Trim()[1..] + " " : "";
            var modifier = Overriding ? "override" : cell.Spot == Spot.Below ? "virtual" : "";
            return $"{verb}{authorize}{own}{returned}{Signature("Run", ServedParameters, modifier)} => {Result};";
        }
    }

    private string Verb => (Body ? "[Post(\"" : "[Get(\"")
        + (cell.Kind is Kind.Gate or Kind.Permission ? Route : "x") + "\")] ";

    private string Tool
    {
        get
        {
            var access = cell.Kind switch
            {
                Kind.Access when cell.Spot == Spot.Served => "",
                Kind.Gate or Kind.Permission => Classified,
                _ => Unscoped,
            };
            return "[McpTool(\"a.x\", Description = \"d\", Mask = \"m\", View = typeof(View), "
                + "Serialized = typeof(Json))] " + access;
        }
    }

    private string Unrelated => cell.Spot != Spot.Unrelated ? ""
        : Current ? $"public Task Other({Attribute}Guid userId) => Task.CompletedTask;"
        : Attribute + "public Task Other() => Task.CompletedTask;";

    private string BoundBody
    {
        get
        {
            var member = Current ? "Guid" : "string";
            return cell.Spot switch
            {
                Spot.BodyType => Attribute + "public sealed record Body(string Name);\n",
                Spot.BodyMember => $"public sealed record Body({Attribute}{member} Name);\n",
                Spot.BodyProperty => $"public sealed record Body([property: {Attribute.Trim()[1..]} string Name);\n",
                Spot.BodyInterface => Attribute + "public interface IOwned { }\n"
                    + "public sealed record Body(string Name) : IOwned;\n",
                _ => "",
            };
        }
    }

    internal string Member
    {
        get
        {
            var controller = cell.Surface == Surface.Rest ? "[ApiController(\"a\")] " : "";
            var constructor = cell.Spot == Spot.Constructor ? At(Spot.Constructor) + "public A() { }" : "";
            var type = At(Spot.Type);
            var served = $"{BoundBody}{type}{controller}public class A{Inherits} "
                + $"{{ {constructor} {Served} {Unrelated} }}";
            if (cell.Spot == Spot.Deriving) served += $"\n{At(Spot.Deriving)}public class L : A {{ }}";
            if (cell.Spot == Spot.Below)
                served += $"\npublic class L : A {{ {OnMethod(Spot.Below)}"
                    + $"{Signature("Run", Parameters(Spot.Below), "override")} => {Result}; }}";
            return served + "\n";
        }
    }
}

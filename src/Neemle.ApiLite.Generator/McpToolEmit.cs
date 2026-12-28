using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class McpToolEmit
{
    internal sealed record Tool(string Name, string Method, IReadOnlyList<CsStatement> Body, bool HandsRefusal);

    internal sealed record Reader(
        string Method, string Type, IReadOnlyList<CsStatement> Bindings, IReadOnlyList<CsExpression> Args,
        bool Value = false);

    internal sealed record Schema(string Tool, string Json);

    internal sealed record AccessRow(
        string Tool, bool Authorize, string? Permission, bool ResourceBound, string? Schemes = null);

    private const string Task = "global::System.Threading.Tasks.Task";
    private const string JsonElement = "global::System.Text.Json.JsonElement";
    private const string ArgumentsType = "global::Neemle.ApiLite.McpArguments";
    private const string ServiceProvider = "global::System.IServiceProvider";
    private const string Guid = "global::System.Guid";
    private const string CancellationToken = "global::System.Threading.CancellationToken";

    internal static string Render(
        string ns, string accessibility, string type, string patType, ApiLiteBindings b,
        IReadOnlyList<Tool> tools, IReadOnlyList<Reader> readers, IReadOnlyList<CsExpression> catalogue,
        IReadOnlyList<Schema> schemas, bool typedArguments, CsExpression? wrapperRecord)
    {
        var cls = CsEmit.Document(ns).Class(type).Modifier(accessibility).Partial();
        foreach (var tool in tools)
            cls = cls.Method(Cs.Generic(Task, Cs.Type<string>()), tool.Method).Private().Async()
                .Parameter(Cs.Type(ServiceProvider), "__sp")
                .Parameter(TypeOf(patType), "__pat")
                .Parameter(Cs.Type<string>(), "__id")
                .Parameter(Cs.Type(Guid), "__uid")
                .Parameter(Cs.Type(JsonElement), "__a")
                .Parameter(Cs.Type(CancellationToken), "__ct")
                .Body(tool.Body.ToArray()).End();

        if (wrapperRecord is not null)
            cls = cls.Method(Cs.Generic(Task, Cs.Type<string>()), McpToolGenerator.WrapperRefused)
                .Private().Static().Async()
                .Parameter(Cs.Type(ServiceProvider), "__sp")
                .Parameter(Cs.Type(Guid), "__uid")
                .Parameter(Cs.Type<string>(), "__tool")
                .Parameter(Cs.Type<string>(), "__answer")
                .Body(Cs.Statement(Cs.Await(wrapperRecord)), Cs.Return(Cs.Id("__answer"))).End();

        foreach (var reader in readers)
        {
            var statements = new List<CsStatement>
            {
                Assign("__v", reader.Value ? CsEmit.Default() : Cs.Literal(null)),
                Assign("__err", Cs.Literal("")),
            };
            statements.AddRange(reader.Bindings);
            statements.Add(Assign("__v", New(TypeOf(reader.Type), reader.Args.ToArray())));
            statements.Add(Cs.Return(Cs.Literal(true)));
            cls = cls.Method(Cs.Type<bool>(), reader.Method).Private().Static()
                .Parameter(Cs.Type(JsonElement), "__el")
                .Parameter(Cs.Type<string>(), "__path")
                .Parameter(reader.Value ? TypeOf(reader.Type) : TypeOf(reader.Type).Nullable(), "__v", "out")
                .Parameter(Cs.Type<string>(), "__err", "out")
                .Body(statements.ToArray()).End();
        }

        var spec = TypeOf(b.McpToolSpec);
        cls = cls.Method(Cs.Generic("global::System.Collections.Generic.IReadOnlyList", spec), "GeneratedCatalogue")
            .Private().Static().Expression(ArrayOf(spec, catalogue.ToArray())).End();

        var dictionary = Cs.Generic("global::System.Collections.Generic.Dictionary", Cs.Type<string>(), Cs.Type<string>());
        var outputSchemas = New(dictionary, TypeRef("System.StringComparer").Member("Ordinal")) with
        {
            Initializer = Initializer(schemas
                .Select(s => Cs.Assign(ImplicitIndex(Cs.Literal(s.Tool)), Cs.Literal(s.Json)))
                .ToArray()),
        };
        cls = cls.Method(
                Cs.Generic("global::System.Collections.Generic.IReadOnlyDictionary", Cs.Type<string>(), Cs.Type<string>()),
                "GeneratedOutputSchemas")
            .Private().Static().Expression(outputSchemas).End();

        // The switch is in the token-carrying method, which the generated Dispatch override calls with the token of the
        // request. GeneratedTool keeps its six arguments (a host written before the token, and what reaches it by
        // reflection, call it that way) and forwards with no token. The two have different names: an overload would make a
        // lookup by name ambiguous.
        var forwarded = new[] { "__sp", "__pat", "__id", "__uid", "__a", "__ct" }.Select(Cs.Id).ToArray();
        var arms = tools
            .Select(t => Cs.Arm(Cs.ConstantPattern(Cs.Literal(t.Name)), Cs.Id(t.Method).Call(forwarded)))
            .Append(Cs.Arm(Cs.DiscardPattern(), Cs.Literal(null)))
            .ToArray();
        cls = cls.Method(Cs.Generic(Task, Cs.Type<string>()).Nullable(), "GeneratedToolWithToken").Private()
            .Parameter(Cs.Type<string>(), "__name")
            .Parameter(Cs.Type(ServiceProvider), "__sp")
            .Parameter(TypeOf(patType), "__pat")
            .Parameter(Cs.Type<string>(), "__id")
            .Parameter(Cs.Type(Guid), "__uid")
            .Parameter(Cs.Type(JsonElement), "__a")
            .Parameter(Cs.Type(CancellationToken), "__ct")
            .Expression(Cs.SwitchExpression(Cs.Id("__name"), arms)).End();
        cls = cls.Method(Cs.Generic(Task, Cs.Type<string>()).Nullable(), "GeneratedTool").Private()
            .Parameter(Cs.Type<string>(), "__name")
            .Parameter(Cs.Type(ServiceProvider), "__sp")
            .Parameter(TypeOf(patType), "__pat")
            .Parameter(Cs.Type<string>(), "__id")
            .Parameter(Cs.Type(Guid), "__uid")
            .Parameter(Cs.Type(JsonElement), "__a")
            .Expression(Cs.Id("GeneratedToolWithToken").Call(
                Cs.Id("__name"), Cs.Id("__sp"), Cs.Id("__pat"), Cs.Id("__id"), Cs.Id("__uid"), Cs.Id("__a"),
                TypeRef("System.Threading.CancellationToken").Member("None"))).End();

        // The same dispatch for a host that holds the arguments as McpArguments and never the JSON node behind them.
        if (typedArguments)
            cls = cls.Method(Cs.Generic(Task, Cs.Type<string>()).Nullable(), "GeneratedToolCall").Private()
            .Parameter(Cs.Type<string>(), "__name")
            .Parameter(Cs.Type(ServiceProvider), "__sp")
            .Parameter(TypeOf(patType), "__pat")
            .Parameter(Cs.Type<string>(), "__id")
            .Parameter(Cs.Type(Guid), "__uid")
            .Parameter(Cs.Type(ArgumentsType), "__a")
            .Expression(Cs.Id("GeneratedTool").Call(
                Cs.Id("__name"), Cs.Id("__sp"), Cs.Id("__pat"), Cs.Id("__id"), Cs.Id("__uid"), Cs.Id("__a").Member("Json"))).End();

        return cls.End().Render();
    }

    internal static CsExpression AccessTable(IEnumerable<AccessRow> rows)
    {
        var access = TypeOf("Neemle.ApiLite.McpGeneratedToolAccess");
        var items = rows.GroupBy(r => r.Tool, StringComparer.Ordinal).Select(g => g.First())
            .OrderBy(r => r.Tool, StringComparer.Ordinal)
            .Select(r => Cs.Assign(ImplicitIndex(Cs.Literal(r.Tool)), Row(access, r)))
            .ToArray();
        var dictionary = Cs.Generic("global::System.Collections.Generic.Dictionary", Cs.Type<string>(), access);
        return New(dictionary, TypeRef("System.StringComparer").Member("Ordinal")) with
        {
            Initializer = Initializer(items),
        };
    }

    private static CsExpression Row(CsType access, AccessRow row)
    {
        var created = New(
            access, Cs.Literal(row.Authorize), Cs.Literal(row.Permission), Cs.Literal(row.ResourceBound));
        return row.Schemes is { } schemes
            ? created with { Initializer = Initializer(Cs.Assign(Cs.Id("Schemes"), Cs.Literal(schemes))) }
            : created;
    }

    internal static CsExpression TypeRef(string display) => new CsExpression(ExpressionKind.TypeReference, "", Values<CsExpression>.Empty)
    {
        Type = TypeOf(display),
    };

    internal static CsStatement Assign(string local, CsExpression value) => Cs.Statement(Cs.Assign(Cs.Id(local), value));

    internal static CsExpression Not(CsExpression operand) => Cs.Unary(CsOperator.Not, operand);

    internal static CsExpression Out(CsExpression target) =>
        new CsExpression(ExpressionKind.Argument, "", new[] { target }) { ArgumentModifier = ArgumentModifier.Out };

    internal static CsExpression OutVar(string local) =>
        Out(new CsExpression(ExpressionKind.Declaration, local, Values<CsExpression>.Empty));

    internal static CsExpression Argument(string name, CsExpression value) =>
        new CsExpression(ExpressionKind.Argument, name, new[] { value });

    internal static CsExpression New(CsType? type, params CsExpression[] arguments) =>
        new CsExpression(ExpressionKind.New, "", arguments) { Type = type };

    internal static CsExpression Initializer(params CsExpression[] items) =>
        new CsExpression(ExpressionKind.Initializer, "", items);

    internal static CsExpression ArrayOf(CsType element, params CsExpression[] items) =>
        new CsExpression(ExpressionKind.Array, "", Values<CsExpression>.Empty) { Type = element, Initializer = Initializer(items) };

    internal static CsExpression ImplicitIndex(CsExpression key) =>
        new CsExpression(ExpressionKind.ImplicitIndex, "", new[] { key });

    internal static CsExpression Collection(params CsExpression[] items) =>
        new CsExpression(ExpressionKind.Collection, "", items);

    internal static CsExpression Tuple(params CsExpression[] items) =>
        new CsExpression(ExpressionKind.Tuple, "", items);

    internal static CsExpression Conditional(CsExpression condition, CsExpression whenTrue, CsExpression whenFalse) =>
        new CsExpression(ExpressionKind.Conditional, "", new[] { condition, whenTrue, whenFalse });

    internal static CsExpression Is(CsExpression value, CsPattern pattern) =>
        new CsExpression(ExpressionKind.Is, "", new[] { value }) { Pattern = pattern };

    internal static CsExpression IsNot(CsExpression value, CsPattern pattern) => Is(value, Cs.NotPattern(pattern));

    internal static CsPattern Capture(string local) => new CsPattern(PatternKind.Recursive) { HasProperties = true, Name = local };

    internal static CsPattern Property(string member, CsPattern pattern) =>
        new CsPattern(PatternKind.Property) { Name = member, Patterns = new[] { pattern } };

    internal static CsPattern Properties(params CsPattern[] members) =>
        new CsPattern(PatternKind.Recursive) { HasProperties = true, Properties = members };

    private const int LinearOperands = 32;

    internal static CsPattern AnyOf(IEnumerable<CsPattern> patterns)
    {
        var all = patterns.ToList();
        return all.Count <= LinearOperands ? all.Aggregate(Cs.OrPattern) : Balanced(all, 0, all.Count, Cs.OrPattern);
    }

    private static T Balanced<T>(IReadOnlyList<T> operands, int from, int count, Func<T, T, T> join)
    {
        if (count == 1) return operands[from];
        var half = count / 2;
        return join(Balanced(operands, from, half, join), Balanced(operands, from + half, count - half, join));
    }

    internal static CsExpression Sum(IEnumerable<CsExpression> parts) =>
        parts.Aggregate((left, right) => Cs.Binary(CsOperator.Add, left, right));

    internal static CsExpression FirstOf(IReadOnlyList<CsExpression> reads) =>
        reads.Count <= LinearOperands
            ? reads.Reverse().Aggregate((right, left) => Coalesce(left, right))
            : Balanced(reads, 0, reads.Count, Coalesce);

    private static CsExpression Coalesce(CsExpression left, CsExpression right) =>
        Cs.Binary(CsOperator.Coalesce, left, right);

    internal static CsExpression Generic(CsExpression member, CsType argument) =>
        member with { TypeArguments = new Values<CsType>(new[] { argument }) };

    internal static CsType TypeOf(string display)
    {
        var at = 0;
        var type = ParseType(display, ref at, true);
        return at == display.Length ? type : new CsType("global::" + display);
    }

    private static CsType ParseType(string s, ref int at, bool global)
    {
        Skip(s, ref at);
        CsType type;
        if (at < s.Length && s[at] == '(')
        {
            at++;
            var elements = new List<TupleElement>();
            while (at < s.Length)
            {
                var element = ParseType(s, ref at, false);
                Skip(s, ref at);
                var name = Word(s, ref at);
                elements.Add(new TupleElement(element, name.Length == 0 ? null : name));
                Skip(s, ref at);
                if (at < s.Length && s[at] == ',') { at++; continue; }
                if (at < s.Length && s[at] == ')') at++;
                break;
            }
            type = Cs.Tuple(elements.ToArray());
        }
        else
        {
            var name = Qualified(s, ref at);
            type = new CsType(global ? "global::" + name : name);
            if (at < s.Length && s[at] == '<') type = type.Generic(Arguments(s, ref at));
            while (at + 1 < s.Length && s[at] == '.' && Start(s[at + 1]))
            {
                at++;
                var nested = Word(s, ref at);
                var arguments = at < s.Length && s[at] == '<' ? Arguments(s, ref at) : new CsType[0];
                type = new CsType(nested) { Form = TypeForm.Nested, Element = type, Arguments = arguments };
            }
        }

        while (at < s.Length)
        {
            if (s[at] == '?') { type = type.Nullable(); at++; continue; }
            if (s[at] != '[') break;
            var rank = 1;
            at++;
            while (at < s.Length && s[at] != ']') { if (s[at] == ',') rank++; at++; }
            at++;
            type = type.Array(rank);
        }
        return type;
    }

    private static CsType[] Arguments(string s, ref int at)
    {
        var arguments = new List<CsType>();
        at++;
        while (at < s.Length)
        {
            arguments.Add(ParseType(s, ref at, false));
            Skip(s, ref at);
            if (at < s.Length && s[at] == ',') { at++; continue; }
            if (at < s.Length && s[at] == '>') at++;
            break;
        }
        return arguments.ToArray();
    }

    private static string Qualified(string s, ref int at)
    {
        var start = at;
        while (at < s.Length && (Part(s[at]) || s[at] == ':' || (s[at] == '.' && at + 1 < s.Length && Start(s[at + 1]))))
            at++;
        return s.Substring(start, at - start);
    }

    private static string Word(string s, ref int at)
    {
        var start = at;
        while (at < s.Length && Part(s[at])) at++;
        return s.Substring(start, at - start);
    }

    private static void Skip(string s, ref int at)
    {
        while (at < s.Length && s[at] == ' ') at++;
    }

    private static bool Start(char c) => char.IsLetter(c) || c == '_' || c == '@';

    private static bool Part(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '@';
}

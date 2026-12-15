using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class UncheckedBodyMatrixTests
{
    private const string HostName = "MatrixHost";

    private const string LibraryName = "MatrixLibrary";

    private const string Usings = "using Neemle.ApiLite.Validation;\n";

    private const string NotReadable = "its getter is not public or internal";

    private const string Friendly = "its getter is internal to another assembly";

    private const string NoGetter = "it has no getter";

    private const string Unseen = "it has no getter this assembly can see";

    private const string Hidden = "it is hidden by a member of the same name";

    private const BindingFlags Declared =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public enum Origin
    {
        Source,
        Referenced,
        Friend,
    }

    public enum Access
    {
        Public,
        Internal,
        Protected,
        ProtectedInternal,
        InternalGet,
        ProtectedGet,
        PrivateGet,
        Private,
        SetOnly,
        PlainInternal,
        PlainInternalGet,
    }

    public enum Form
    {
        None,
        Get,
        Set,
        Both,
        Sealed,
        Middle,
        HiddenPublic,
        HiddenPrivate,
        LibraryOverride,
        LibrarySetOnly,
    }

    public static TheoryData<Origin, string> Rows() =>
        Cross("required", "pattern", "refused", "mixed", "template", "mistyped");

    public static TheoryData<Origin, string> GenericRows()
    {
        var data = new TheoryData<Origin, string>();
        foreach (var origin in new[] { Origin.Source, Origin.Referenced })
            foreach (var rule in new[] { "required", "pattern", "refused", "mixed" })
                data.Add(origin, rule);
        return data;
    }

    private static TheoryData<Origin, string> Cross(params string[] rules)
    {
        var data = new TheoryData<Origin, string>();
        foreach (var origin in Enum.GetValues<Origin>())
            foreach (var rule in rules)
                data.Add(origin, rule);
        return data;
    }

    [Theory(DisplayName = "[SEC] every inherited, overridden or hidden shape is checked or draws one true diagnostic")]
    [MemberData(nameof(Rows))]
    public void Every_shape_is_checked_or_reported(Origin origin, string rule)
    {
        var cells =
            (from access in Enum.GetValues<Access>()
             from form in Enum.GetValues<Form>()
             from others in new[] { false, true }
             where Legal(origin, access, form)
             select Shape(origin, rule, access, form, others)).ToList();

        Prove(origin, rule, cells);
    }

    [Theory(DisplayName = "[SEC] every shape over a generic base the host closes is checked or draws one diagnostic")]
    [MemberData(nameof(GenericRows))]
    public void Every_closed_generic_shape_is_checked_or_reported(Origin origin, string rule)
    {
        var cells =
            (from access in new[] { Access.Public, Access.Protected, Access.Private }
             from middle in new[] { "none", "override", "generic" }
             from others in new[] { false, true }
             where access != Access.Private || middle == "none"
             select Generic(origin, rule, access, middle, others)).ToList();

        Prove(origin, rule, cells);
    }

    [Theory(DisplayName = "[SEC] a host member of the same name hides a base rule only when d.Name would bind to it")]
    [InlineData("[Required] public string? Code { get; set; }", "public class Code<T> { }", true, "")]
    [InlineData("[Required] public string? Code { get; set; }", "public new void Code<T>() { }", false,
        "APILITE032", Hidden)]
    [InlineData("[Required] public string? this[int i] { set { } }",
        "public string this[string s] => s;", false, "APILITE032")]
    [InlineData("[Required] public string? this[int i] { set { } }", "", false, "APILITE032")]
    public void A_hiding_member_of_another_signature(
        string declared, string member, bool refused, string ids, string reason = Unseen)
    {
        var cell = new Cell(
            "name", $"public class Base {{ {declared} }}",
            $"public sealed class Host : Base {{ {member} }}",
            ids.Split(',', StringSplitOptions.RemoveEmptyEntries), refused, reason);

        Prove(Origin.Referenced, "required", [cell]);
    }

    [Theory(DisplayName = "[SEC] an override with a rule of its own reports each rule it cannot check once")]
    [InlineData(Origin.Source)]
    [InlineData(Origin.Referenced)]
    public void An_override_with_a_rule_of_its_own(Origin origin)
    {
        var cells =
            (from access in new[] { Access.Public, Access.Protected }
             from inherited in new[] { "required", "refused" }
             from added in new[] { "required", "template" }
             from others in new[] { false, true }
             select Adding(origin, inherited, added, access, others)).ToList();

        Prove(origin, "required", cells);
    }

    private static bool Legal(Origin origin, Access access, Form form)
    {
        if (form is Form.None or Form.HiddenPublic or Form.HiddenPrivate) return true;
        if (access is Access.PrivateGet or Access.Private or Access.PlainInternal or Access.PlainInternalGet)
            return false;
        if (form is Form.LibraryOverride or Form.LibrarySetOnly)
            return origin != Origin.Source && (access != Access.SetOnly || form == Form.LibrarySetOnly);
        if (access == Access.SetOnly) return form is not (Form.Get or Form.Both);
        if (origin != Origin.Referenced) return true;
        return access != Access.Internal && (access != Access.InternalGet || form == Form.Set);
    }

    private static bool Overrides(Form form) =>
        form is Form.Get or Form.Set or Form.Both or Form.Sealed or Form.Middle;

    private static bool Readable(Origin origin, Access access, Form form) => access switch
    {
        Access.Public => true,
        Access.PlainInternal or Access.PlainInternalGet => origin == Origin.Source,
        Access.Internal or Access.ProtectedInternal or Access.InternalGet =>
            origin == Origin.Source || (origin == Origin.Friend && Overrides(form) && form != Form.Set),
        _ => false,
    };

    private static bool Imported(Origin origin, Access access) =>
        origin == Origin.Source
        || (access != Access.Private && (origin == Origin.Friend || access != Access.PlainInternal));

    private static string? Error(string rule) => rule switch
    {
        "refused" or "mixed" => "APILITE043",
        "template" => "APILITE041",
        "mistyped" => "APILITE042",
        _ => null,
    };

    private static bool Usable(string rule) => rule is "required" or "pattern" or "mixed";

    private static string Attribute(string rule) => rule switch
    {
        "required" => "[Required]",
        "pattern" => "[Pattern(\"^a+$\")]",
        "refused" => "[Pattern(\"(?=a)\")]",
        "mixed" => "[Required] [Pattern(\"(?=a)\")]",
        "template" => "[Required(ErrorMessage = \"{Nope}\")]",
        _ => "[Pattern(\"a\")]",
    };

    private static string Declaration(Access access, string type) => access switch
    {
        Access.Public => $"public virtual {type} Code {{ get; set; }}",
        Access.Internal => $"internal virtual {type} Code {{ get; set; }}",
        Access.Protected => $"protected virtual {type} Code {{ get; set; }}",
        Access.ProtectedInternal => $"protected internal virtual {type} Code {{ get; set; }}",
        Access.InternalGet => $"public virtual {type} Code {{ internal get; set; }}",
        Access.ProtectedGet => $"public virtual {type} Code {{ protected get; set; }}",
        Access.PrivateGet => $"public {type} Code {{ private get; set; }}",
        Access.SetOnly => $"public virtual {type} Code {{ set {{ }} }}",
        Access.PlainInternal => $"internal {type} Code {{ get; set; }}",
        Access.PlainInternalGet => $"public {type} Code {{ internal get; set; }}",
        _ => $"private {type} Code {{ get; set; }}",
    };

    private static string Override(Origin origin, Access access, Form form, string type)
    {
        var modifier = access switch
        {
            Access.Internal => "internal",
            Access.Protected => "protected",
            Access.ProtectedInternal => origin == Origin.Referenced ? "protected" : "protected internal",
            _ => "public",
        };
        var restricted = access switch
        {
            Access.InternalGet => "internal ",
            Access.ProtectedGet => "protected ",
            _ => "",
        };
        var get = form == Form.Set || access == Access.SetOnly ? "" : restricted + "get => base.Code; ";
        var set = form == Form.Get ? "" : "set => base.Code = value;";
        var closed = form == Form.Sealed ? "sealed " : "";
        return $"{modifier} {closed}override {type} Code {{ {get}{set} }}";
    }

    private static string Classes(Origin origin, Access access, Form form, string type, string other)
    {
        if (form == Form.Middle)
            return $"public class HostMiddle : Base {{ {Override(origin, access, form, type)} }}\n"
                + $"public sealed class Host : HostMiddle {{ {other} }}";
        var member = form switch
        {
            Form.None or Form.LibraryOverride or Form.LibrarySetOnly => "",
            Form.HiddenPublic => $"public new {type} Code {{ get; set; }}",
            Form.HiddenPrivate => $"private new {type} Code {{ get; set; }}",
            _ => Override(origin, access, form, type),
        };
        return $"public class Host : Base {{ {member} {other} }}";
    }

    private static string Other(bool others) => others ? "[Required] public string? Other { get; set; } = \"x\";" : "";

    private static Cell Shape(Origin origin, string rule, Access access, Form form, bool others)
    {
        var type = rule == "mistyped" ? "int" : "string?";
        var seen = Imported(origin, access) && form != Form.HiddenPublic;
        var readable = Readable(origin, access, form);
        var expected = origin == Origin.Source
            ? AtSource(rule, readable, Overrides(form))
            : AtReference(rule, seen, readable, form == Form.Middle);
        var declared = $"{Attribute(rule)} {Declaration(access, type)}";
        var library = form is Form.LibraryOverride or Form.LibrarySetOnly;
        var inner = form == Form.LibrarySetOnly ? Form.Set : Form.Both;
        return new Cell(
            $"{access} {form} others={others}",
            library
                ? $"public class Root {{ {declared} }}\n"
                    + $"public class Base : Root {{ {Override(Origin.Source, access, inner, type)} }}"
                : $"public class Base {{ {declared} }}",
            Classes(origin, access, form, type, Other(others)),
            expected, seen && readable && Usable(rule), Reason(origin, access, form));
    }

    private static Cell Adding(Origin origin, string inherited, string added, Access access, bool others)
    {
        var readable = access == Access.Public;
        var expected = new List<string>();
        if (inherited == "refused" && (origin == Origin.Source || readable)) expected.Add("APILITE043");
        if (added == "template") expected.Add("APILITE041");
        if (origin == Origin.Source && !readable && Usable(inherited)) expected.Add("APILITE032");
        var overrideSkips = origin == Origin.Referenced || Usable(inherited) || Usable(added);
        if (!readable && overrideSkips) expected.Add("APILITE032");
        var member = Override(origin, access, Form.Both, "string?");
        return new Cell(
            $"{access} inherited={inherited} added={added} others={others}",
            $"public class Base {{ {Attribute(inherited)} {Declaration(access, "string?")} }}",
            $"public class Host : Base {{ {Attribute(added)} {member} {Other(others)} }}",
            [.. expected], readable && (Usable(inherited) || Usable(added)), NotReadable);
    }

    private static string[] AtSource(string rule, bool readable, bool overridden)
    {
        var expected = new List<string>();
        if (Error(rule) is { } error) expected.Add(error);
        if (!readable && Usable(rule))
            expected.AddRange(overridden ? ["APILITE032", "APILITE032"] : ["APILITE032"]);
        return [.. expected];
    }

    private static string[] AtReference(string rule, bool seen, bool readable, bool twice)
    {
        if (!seen) return [];
        if (!readable) return ["APILITE032"];
        if (Error(rule) is not { } error) return [];
        return twice ? [error, error] : [error];
    }

    private static string Reason(Origin origin, Access access, Form form)
    {
        if (access == Access.SetOnly) return origin == Origin.Source ? NoGetter : Unseen;
        if (origin == Origin.Source) return NotReadable;
        if (access == Access.PrivateGet || (origin == Origin.Referenced && access == Access.PlainInternalGet))
            return Unseen;
        if (access is Access.Protected or Access.ProtectedGet) return NotReadable;
        var own = access == Access.ProtectedInternal && Overrides(form) && form != Form.Set;
        return own ? NotReadable : Friendly;
    }

    private static Cell Generic(Origin origin, string rule, Access access, string middle, bool others)
    {
        var modifier = access.ToString().ToLowerInvariant();
        var virtually = access == Access.Private ? "" : "virtual ";
        var member = $"{modifier} override string? Code {{ get => base.Code; set => base.Code = value; }}";
        var open = $"{modifier} override T? Code {{ get => base.Code; set => base.Code = value; }}";
        var classes = middle switch
        {
            "none" => $"public sealed class Host : Base<string> {{ {Other(others)} }}",
            "override" => $"public class Host : Base<string> {{ {member} {Other(others)} }}",
            _ => $"public class HostMiddle<T> : Base<T> {{ {open} }}\n"
                + $"public sealed class Host : HostMiddle<string> {{ {Other(others)} }}",
        };
        var readable = access == Access.Public;
        var seen = origin == Origin.Source || access != Access.Private;
        var expected = origin == Origin.Source
            ? AtSource(rule, readable, false)
            : AtReference(rule, seen, readable, middle == "generic" && Error(rule) is not null);
        return new Cell(
            $"generic {access} {middle} others={others}",
            $"public class Base<T> {{ {Attribute(rule)} {modifier} {virtually}T? Code {{ get; set; }} }}",
            classes, expected, seen && readable && Usable(rule), NotReadable);
    }

    private static void Prove(Origin origin, string rule, IReadOnlyList<Cell> cells)
    {
        var library = origin == Origin.Source ? null : Library(origin, cells);
        var references = GeneratorCompileHarness.ShippedReferences().ToList();
        if (library is not null) references.Add(MetadataReference.CreateFromImage(library));
        var trees = cells.Select((cell, n) => GeneratorCompileHarness.Parse(
            $"{Usings}namespace C{n};\n{(library is null ? cell.Base : "")}\n{cell.Host}", path: $"/cells/{n}.cs"));
        var compilation = GeneratorCompileHarness.Compile(HostName, trees, references);
        Assert.Empty(Errors(compilation));

        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        Assert.Empty(Errors(run.Output));
        var assembly = Load(library, Image(run.Output));
        var reports = run.Diagnostics.ToLookup(d => d.Location.GetLineSpan().Path);
        var failures = cells.SelectMany((cell, n) => Judge(
            origin, cell, [.. reports[$"/cells/{n}.cs"]], Refuses(assembly, $"C{n}", rule))).ToList();
        Assert.True(failures.Count == 0, $"{failures.Count} of {cells.Count} cells:\n" + string.Join("\n", failures));
        Assert.Equal(cells.Sum(cell => cell.Expected.Length), run.Diagnostics.Length);
    }

    private static IEnumerable<string> Judge(
        Origin origin, Cell cell, IReadOnlyList<Diagnostic> reports, bool refused)
    {
        var ids = string.Join(",", reports.Select(d => d.Id).Order(StringComparer.Ordinal));
        var wanted = string.Join(",", cell.Expected.Order(StringComparer.Ordinal));
        if (ids != wanted) yield return $"  {cell.Name}: reported '{ids}', wanted '{wanted}'";
        if (refused != cell.Refused) yield return $"  {cell.Name}: checked at run time is {refused}";
        var advice = cell.Reason == Hidden ? "Rename the member that hides it"
            : origin == Origin.Source ? "Give the property a public or internal getter"
            : "Give the property a public getter";
        foreach (var message in reports.Where(d => d.Id == "APILITE032").Select(d => d.GetMessage()))
        {
            var indexer = message.Contains("this[]", StringComparison.Ordinal);
            if (!indexer && !message.Contains($"not checked: {cell.Reason}. ", StringComparison.Ordinal))
                yield return $"  {cell.Name}: reason is not '{cell.Reason}': {message}";
            if (!indexer && !message.Contains(advice, StringComparison.Ordinal))
                yield return $"  {cell.Name}: advice is not '{advice}'";
        }
    }

    private static byte[] Library(Origin origin, IReadOnlyList<Cell> cells)
    {
        var trees = cells
            .Select((cell, n) => GeneratorCompileHarness.Parse($"{Usings}namespace C{n};\n{cell.Base}"))
            .ToList();
        if (origin == Origin.Friend)
            trees.Add(GeneratorCompileHarness.Parse(
                $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{HostName}\")]"));
        return Image(GeneratorCompileHarness.Compile(LibraryName, trees, GeneratorCompileHarness.ShippedReferences()));
    }

    private static byte[] Image(Compilation compilation)
    {
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return stream.ToArray();
    }

    private static IEnumerable<string> Errors(Compilation compilation) => compilation.GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error)
        .Select(d => d.ToString());

    private static Assembly Load(byte[]? library, byte[] host)
    {
        var context = new AssemblyLoadContext(HostName, isCollectible: true);
        if (library is not null)
        {
            var loaded = context.LoadFromStream(new MemoryStream(library));
            context.Resolving += (_, name) => name.Name == LibraryName ? loaded : null;
        }
        return context.LoadFromStream(new MemoryStream(host));
    }

    private static bool Refuses(Assembly assembly, string space, string rule)
    {
        var host = assembly.GetType(space + ".Host")!;
        var validate = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")?
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "Validate" && m.GetParameters()[0].ParameterType == host);
        if (validate is null) return false;
        var body = Activator.CreateInstance(host)!;
        if (rule == "pattern") Write(body, "b");
        return validate.Invoke(null, [body]) is string message && message.Contains("Code", StringComparison.Ordinal);
    }

    private static void Write(object body, string value)
    {
        for (var x = body.GetType(); x is not null; x = x.BaseType)
            if (x.Name.StartsWith("Base", StringComparison.Ordinal))
                x.GetProperty("Code", Declared)?.SetMethod?.Invoke(body, [value]);
    }

    private sealed record Cell(
        string Name, string Base, string Host, string[] Expected, bool Refused, string Reason);
}

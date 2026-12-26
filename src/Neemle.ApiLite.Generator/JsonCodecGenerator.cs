using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.JsonLite.Emit;

namespace Neemle.ApiLite.Generator;

// Emits the JSON codecs of this assembly through the embedded Neemle.JsonLite emitter: one codec class that registers a
// reader and a writer for every type the generated endpoints and MCP tools read or write. The roots are the request
// bodies, the T of every Task<Outcome<T>> action, every [McpEnvelope] type, the T of every JsonLiteResult<T> the source
// writes, and whatever the consumer names itself with [JsonLiteRoot] on a type, [assembly: JsonLiteRoot(typeof(T))] or the
// JsonLiteRootAttributes build property. Nothing is emitted with
// ApiLiteJson=stj, where the System.Text.Json context of the assembly does the work.
[Generator]
public sealed class JsonCodecGenerator : IIncrementalGenerator
{
    internal const string HintName = "ApiLite.JsonCodecs.g.cs";
    internal const string EnvelopeAttribute = "Neemle.ApiLite.McpEnvelopeAttribute";
    internal const string WireIgnoreAttribute = "Neemle.ApiLite.WireIgnoreAttribute";
    private const string ControllerAttribute = "Neemle.ApiLite.ApiControllerAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var settings = context.AnalyzerConfigOptionsProvider.Select(static (o, _) => Settings.From(o.GlobalOptions));
        var output = context.CompilationProvider.Combine(settings).Select(static (pair, cancellation) =>
        {
            var (compilation, settings) = pair;
            if (settings.Bindings.PreCompile || !settings.Bindings.UsesJsonLite) return Output.None;
            var roots = Roots(compilation, settings.Bindings, settings.RootAttributes, cancellation);
            var plan = JsonLiteEmitter.Plan(compilation, roots, settings.Options, cancellation);
            var settingProblems = JsonLiteEmitter.Plan(compilation, [], settings.BuildOptions, cancellation).Diagnostics;
            return new Output(plan, JsonLiteEmitter.DefaultNamespace(compilation), settingProblems);
        });
        context.RegisterApiLiteOutput(output, static (spc, result) =>
        {
            if (result.Plan is null) return;
            foreach (var diagnostic in result.SettingProblems) spc.ReportDiagnostic(diagnostic);
            foreach (var diagnostic in result.Plan.Diagnostics) spc.ReportDiagnostic(diagnostic);
            if (!result.Plan.IsEmpty) spc.AddSource(HintName, JsonLiteEmitter.Render(result.Plan, result.Namespace));
        });
        context.RegisterApiLiteOutput(settings, static (spc, s) =>
        {
            if (s.Bindings.Json is not (ApiLiteBindings.JsonLite or ApiLiteBindings.JsonStj))
                spc.ReportDiagnostic(Diagnostic.Create(UnknownJsonMode, null, s.Bindings.Json));
        });
    }

    // The adapters of the value types this package owns, keyed by metadata name as the emitter looks them up.
    internal static ImmutableDictionary<string, JsonLiteAdapter> Adapters { get; } = new Dictionary<string, JsonLiteAdapter>
    {
        ["Neemle.ApiLite.Clearable`1"] = Adapter("WriteClearable", "ReadClearable"),
        ["Neemle.ApiLite.StrictNumeric`1"] = Adapter("WriteStrictNumeric", "ReadStrictNumeric"),
        ["Neemle.ApiLite.Optional`1"] = Adapter("WriteOptional", "ReadOptional"),
        ["Neemle.ApiLite.McpFragmentValue`1"] = Adapter("WriteFragmentValue", "ReadFragmentValue"),
        ["Neemle.ApiLite.ConfiguredFieldMap"] = Adapter("WriteConfiguredFieldMap", "ReadConfiguredFieldMap"),
        ["Neemle.ApiLite.FieldObjectValue"] = Adapter("WriteFieldObjectValue", "ReadFieldObjectValue"),
        ["System.Object"] = Adapter("WriteObject", "ReadObject"),
        ["System.Double"] = Adapter("WriteDouble", "ReadDouble"),
        ["System.Single"] = Adapter("WriteSingle", "ReadSingle"),
        ["System.Text.Json.JsonElement"] = Adapter("WriteElement", "ReadElement"),
    }.ToImmutableDictionary(StringComparer.Ordinal);

    private static JsonLiteAdapter Adapter(string write, string read) =>
        new("global::Neemle.ApiLite.JsonLiteAdapters." + write, "global::Neemle.ApiLite.JsonLiteAdapters." + read);

    internal static ImmutableArray<ITypeSymbol> Roots(
        Compilation compilation, ApiLiteBindings bindings, ImmutableArray<string> rootAttributes, CancellationToken cancellation)
    {
        var roots = new List<ITypeSymbol>(JsonLiteRoots.Collect(compilation, rootAttributes.Add(EnvelopeAttribute), cancellation));
        foreach (var controller in Controllers(compilation.Assembly.GlobalNamespace))
        {
            cancellation.ThrowIfCancellationRequested();
            roots.AddRange(ApiGenerator.JsonRoots(controller, bindings));
        }
        roots.AddRange(ResultRoots(compilation, cancellation));
        foreach (var assembly in StructuredScope(compilation))
            roots.AddRange(StructuredRoots(assembly.GlobalNamespace, cancellation)
                .Where(t => compilation.IsSymbolAccessibleWithin(t, compilation.Assembly)));
        return roots
            .Select(t => t.WithNullableAnnotation(NullableAnnotation.NotAnnotated))
            .Distinct<ITypeSymbol>(SymbolEqualityComparer.Default)
            .OrderBy(t => t.ToDisplayString(), StringComparer.Ordinal)
            .ToImmutableArray();
    }

    // The T of every JsonLiteResult<T> the assembly's own source writes, by name or as a target-typed new(...): an action or a
    // helper that answers with a status of its own gets the codec it writes without naming the type a second time.
    internal static IEnumerable<ITypeSymbol> ResultRoots(Compilation compilation, CancellationToken cancellation)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            cancellation.ThrowIfCancellationRequested();
            if (tree.GetText(cancellation).ToString().IndexOf(ResultTypeName, StringComparison.Ordinal) < 0) continue;
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot(cancellation).DescendantNodes())
            {
                var named = node switch
                {
                    GenericNameSyntax { Identifier.ValueText: ResultTypeName, TypeArgumentList.Arguments.Count: 1 } =>
                        model.GetTypeInfo(node, cancellation).Type ?? model.GetSymbolInfo(node, cancellation).Symbol as ITypeSymbol,
                    ImplicitObjectCreationExpressionSyntax => model.GetTypeInfo(node, cancellation).Type,
                    _ => null,
                };
                if (named is INamedTypeSymbol { TypeArguments.Length: 1 } result
                    && result.OriginalDefinition.ToDisplayString() == ResultTypeFull
                    && result.TypeArguments[0] is { TypeKind: not TypeKind.Error } value
                    && !OpenGeneric(value))
                    yield return value;
            }
        }
    }

    // The assembly that hosts the MCP tools emits the wrappers of every tool it scans, so it roots their structured values
    // as well; any other assembly roots those of its own tools.
    private static IEnumerable<IAssemblySymbol> StructuredScope(Compilation compilation) =>
        HostsTools(compilation.Assembly.GlobalNamespace) ? McpToolGenerator.Scanned(compilation) : new[] { compilation.Assembly };

    private static bool HostsTools(INamespaceSymbol ns) =>
        ns.GetTypeMembers().Any(t => t.GetAttributes().Any(a => a.ClassName() == McpToolGenerator.HostAttribute))
        || ns.GetNamespaceMembers().Any(HostsTools);

    // The value type of every typed Structured method an [McpTool] of this assembly names: the tool writes it as its
    // structuredContent through the codec emitted for it. A Structured method that returns string writes its own JSON.
    internal static IEnumerable<ITypeSymbol> StructuredRoots(INamespaceSymbol ns, CancellationToken cancellation)
    {
        foreach (var type in ns.GetTypeMembers())
        foreach (var root in StructuredRoots(type, cancellation))
            yield return root;
        foreach (var inner in ns.GetNamespaceMembers())
        foreach (var root in StructuredRoots(inner, cancellation))
            yield return root;
    }

    private static IEnumerable<ITypeSymbol> StructuredRoots(INamedTypeSymbol type, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
        foreach (var tool in method.GetAttributes().Where(a => a.ClassName() == McpToolGenerator.ToolAttribute))
        {
            var view = tool.NamedArguments.FirstOrDefault(a => a.Key == "View").Value.Value as INamedTypeSymbol;
            var name = (tool.NamedArguments.FirstOrDefault(a => a.Key == "Structured").Value.Value as string ?? "").Trim();
            if (view is null || name.Length == 0) continue;
            foreach (var writer in view.GetMembers(name).OfType<IMethodSymbol>())
                if (writer.IsStatic && McpToolGenerator.TypedStructured(writer.ReturnType) is { } value)
                    yield return value;
        }
        foreach (var nested in type.GetTypeMembers())
        foreach (var root in StructuredRoots(nested, cancellation))
            yield return root;
    }

    private const string ResultTypeName = "JsonLiteResult";
    private const string ResultTypeFull = "Neemle.ApiLite.JsonLiteResult<T>";

    private static bool OpenGeneric(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => OpenGeneric(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(OpenGeneric),
        _ => false,
    };

    private static IEnumerable<INamedTypeSymbol> Controllers(INamespaceSymbol ns)
    {
        foreach (var type in ns.GetTypeMembers())
            if (type.TypeKind == TypeKind.Class
                && type.GetAttributes().Any(a => a.ClassName() == ControllerAttribute))
                yield return type;
        foreach (var inner in ns.GetNamespaceMembers())
        foreach (var type in Controllers(inner))
            yield return type;
    }

    // The attributes the JsonLiteRootAttributes build property names: a type that carries one is a codec root.
    // Settings.From reads the list here, and so does every other reader of the property, so that a configured root is
    // the same root everywhere.
    internal static ImmutableArray<string> RootAttributesOf(AnalyzerConfigOptions options) =>
        options.TryGetValue("build_property.JsonLiteRootAttributes", out var value)
            ? value.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim())
                .Where(x => x.Length > 0).ToImmutableArray()
            : ImmutableArray<string>.Empty;

    // The ignore attribute names the codec reads, in the order it reads them (the order is the precedence): the
    // emitter's defaults, the JsonLiteIgnoreAttributes build property, then WireIgnore. Settings.From hands them to
    // the emitter and SeenMembers reads them through here, so a member the codec skips is a member the predicate skips.
    internal static ImmutableArray<string> EffectiveIgnoreNames(AnalyzerConfigOptions options) =>
        JsonLiteEmitOptions.FromBuildProperties(options).IgnoreAttributes.Add(WireIgnoreAttribute);

    private static readonly DiagnosticDescriptor UnknownJsonMode = new(
        "APILITE029", "ApiLiteJson names no JSON path",
        "ApiLiteJson is '{0}'; it must be 'jsonlite' (the default: codecs emitted through the embedded json.lite " +
        "emitter) or 'stj' (the temporary System.Text.Json context path). The jsonlite path is used.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private sealed record Output(JsonLitePlan? Plan, string Namespace, ImmutableArray<Diagnostic> SettingProblems)
    {
        public static Output None { get; } = new(null, "", ImmutableArray<Diagnostic>.Empty);
    }

    // BuildOptions are the emitter options the build properties state; Options are the same plus this package's adapters.
    // The emitter reports a build property it does not recognise while planning with the options it parsed, so those are
    // planned once with no roots to keep that report.
    private sealed class Settings
    {
        public ApiLiteBindings Bindings { get; private set; } = ApiLiteBindings.Default;

        public ImmutableArray<string> RootAttributes { get; private set; } = ImmutableArray<string>.Empty;

        public JsonLiteEmitOptions BuildOptions { get; private set; } = JsonLiteEmitOptions.Default;

        public JsonLiteEmitOptions Options { get; private set; } = JsonLiteEmitOptions.Default;

        public static Settings From(AnalyzerConfigOptions options)
        {
            var emit = JsonLiteEmitOptions.FromBuildProperties(options);
            return new Settings
            {
                Bindings = ApiLiteBindings.From(options),
                RootAttributes = RootAttributesOf(options),
                BuildOptions = emit,
                Options = new JsonLiteEmitOptions
                {
                    Naming = emit.Naming,
                    EnumStyle = emit.EnumStyle,
                    NameAttributes = emit.NameAttributes,
                    IgnoreAttributes = EffectiveIgnoreNames(options),
                    StringEnumAttributes = emit.StringEnumAttributes,
                    EnumMemberNameAttributes = emit.EnumMemberNameAttributes,
                    HonorJsonConverterAttribute = emit.HonorJsonConverterAttribute,
                    Adapters = emit.Adapters.SetItems(Adapters),
                },
            };
        }
    }
}

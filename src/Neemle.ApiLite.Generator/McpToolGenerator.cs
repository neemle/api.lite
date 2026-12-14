using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

[Generator]
public sealed partial class McpToolGenerator : IIncrementalGenerator
{
    internal const string ToolAttribute = "Neemle.ApiLite.McpToolAttribute";
    internal const string ScopeAttribute = "Neemle.ApiLite.McpTenancyAttribute";
    internal const string BoundClass = "Bound";
    internal const string ResolvedClass = "Resolved";
    internal const string TenantFreeClass = "TenantFree";
    internal const string HostAttribute = "Neemle.ApiLite.McpToolHostAttribute";
    internal const string McpArgumentsType = "Neemle.ApiLite.McpArguments";
    internal const string JsonLiteValueType = "Neemle.JsonLite.JsonLiteValue";
    internal const string CatalogueField = "Tools";

    internal const string CurrentUserAttribute = "Neemle.ApiLite.CurrentUserAttribute";
    internal const string CurrentPatAttribute = "Neemle.ApiLite.CurrentPatAttribute";

    internal const string DenialRowsAttribute = "McpDenialRows";

    private readonly ApiLiteBindings B;

    public McpToolGenerator() : this(ApiLiteBindings.Default)
    {
    }

    internal McpToolGenerator(ApiLiteBindings bindings) => B = bindings;

    private string ValidationType => B.McpArgumentValidation;
    private string WireType => B.McpWire;
    private string ArgsType => B.McpArgs;
    private string ClearableType => B.Clearable;
    private string StrictNumericType => B.StrictNumeric;
    private string OutcomeType => B.Outcome;
    private CsExpression Wire => Gen.TypeRef(B.McpWire);
    private CsExpression Args => Gen.TypeRef(B.McpArgs);

    private CsExpression ToolError(params CsExpression[] arguments) =>
        Wire.Member("ToolError").Call(new[] { Cs.Id("__id") }.Concat(arguments).ToArray());

    private CsExpression Envelope(CsExpression kind, CsExpression message) =>
        Wire.Member("BuildToolErrorEnvelope").Call(kind, message);

    private CsExpression ErrorKind(string member) => Gen.TypeRef(B.OutcomeErrorKind).Member(member);

    private static CsStatement Guard(CsExpression condition, params CsStatement[] then) => Cs.If(condition, Cs.Body(then));

    private const string Scope = "__sp";

    private const string Resolver = "Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions";

    private const string AuditMember = "Audit";

    private static readonly string[] AlwaysRequired = [AuditMember, "AdmitTenancy"];

    private static readonly string[] WireRequired = ["ToolError", "ToolText", "BuildToolErrorEnvelope"];

    internal readonly record struct Declared(string Type, bool Required);

    internal readonly record struct Tenancy(
        string Class, string Kind, string IdArg, string Reason, string TenantArg, string ScopeArg,
        string AbsentReason);

    private readonly record struct Binder(
        string Helper, string Catalogue, bool Guard, bool Optional, bool BareString = false,
        string? TypeArg = null, CsExpression[]? Extra = null, string? Schema = null, bool ArrayValues = false,
        bool ObjectValues = false);

    private readonly record struct Bound(
        string Slot, string Argument, string Catalogue, bool Required, bool BareString, string? Hint, bool Guard,
        string? Schema = null, bool ArrayValues = false, bool ObjectValues = false);

    // The name of the step that reads a [McpSchemaConst] property: tracked so a test can see what the step holds.
    internal const string ConstantStep = "ApiLiteMcpConstantRead";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var hosts = context.SyntaxProvider
            .ForAttributeWithMetadataName(HostAttribute,
                static (n, _) => n is ClassDeclarationSyntax,
                static (ctx, _) => SymbolNames.MetadataName((INamedTypeSymbol)ctx.TargetSymbol))
            .Collect();

        var bindings = context.AnalyzerConfigOptionsProvider.Select(static (o, _) => ApiLiteBindings.From(o.GlobalOptions));
        var declarations = ApiPipeline.EffectiveDeclarations(context, context.Flag(), bindings);

        context.RegisterApiLiteOutput(
            hosts.Combine(context.CompilationProvider).Combine(bindings).Combine(declarations),
            static (spc, pair) => new McpToolGenerator(pair.Left.Right).Emit(
                spc, pair.Left.Left.Left, pair.Left.Left.Right, pair.Right));

        McpConstantStage.Register(context);
    }

    private void Emit(
        SourceProductionContext spc, ImmutableArray<string> hostNames, Compilation c, ModelDeclarations declarations)
    {
        if (hostNames.IsDefaultOrEmpty) return;
        if (hostNames.Length > 1)
        {
            Refuse(spc, string.Join(", ", hostNames.OrderBy(x => x)),
                "more than one type carries [McpToolHost]; the generated wrappers reach private helpers on exactly " +
                "one host and cannot be split across two");
            return;
        }
        // The name is the metadata name of a type of this compilation (SymbolNames.MetadataName), which the compilation
        // resolves: it finds a source type before any other, whatever else carries its name.
        var host = c.GetTypeByMetadataName(hostNames[0])!;
        if (host.ContainingType is not null || host.IsGenericType) return;

        var mode = ModeOf(Actions(c), declarations);
        foreach (var required in mode == AccessMode.Legacy ? AlwaysRequired : [AuditMember])
            if (host.ThroughBases(required).Length == 0)
            {
                Refuse(spc, host.ToDisplayString(),
                    $"the host declares no member named '{required}'; a generated wrapper is a partial part of the " +
                    "host and calls that helper directly");
                return;
            }

        if (c.GetTypeByMetadataName(WireType) is not { } wire)
        {
            Refuse(spc, host.ToDisplayString(),
                $"the compilation does not reference {WireType}. Every wrapper writes its answer through that " +
                "runtime type by its fully-qualified name, so the JSON-RPC envelope has ONE implementation no host " +
                "member can shadow");
            return;
        }
        foreach (var required in WireRequired)
            if (wire.GetMembers(required).Length == 0)
            {
                Refuse(spc, host.ToDisplayString(),
                    $"{WireType} declares no member named '{required}', which every generated wrapper calls to write " +
                    "its answer");
                return;
            }

        if (c.GetTypeByMetadataName(ArgsType) is not { } args)
        {
            Refuse(spc, host.ToDisplayString(),
                $"the compilation does not reference {ArgsType}. Every wrapper reads its MCP arguments through that " +
                "runtime type by its fully-qualified name, so an argument has ONE reading no host member can shadow");
            return;
        }

        if (host.ThroughBases("Audit").OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.Length > 0)
            is not { } audit)
        {
            Refuse(spc, host.ToDisplayString(),
                "the host's 'Audit' member takes no parameters, so the wrapper cannot learn the type of the " +
                "authenticated token it has to hand back when a migrated WRITE records what it did");
            return;
        }
        var pat = audit.Parameters[0].Type;
        var patType = pat.ToDisplayString();

        var models = new Dictionary<SyntaxTree, SemanticModel>();
        var catalogue = ReadCatalogue(c, models, host, out var catalogueError);
        if (catalogue is null)
        {
            spc.ReportDiagnostic(Diagnostic.Create(CatalogueDisagrees, null, host.ToDisplayString(), catalogueError));
            return;
        }

        var actions = Actions(c).OrderBy(x => Name(x), System.StringComparer.Ordinal).ToList();
        var ambiguous = false;
        foreach (var claimed in actions.GroupBy(Name, System.StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            spc.ReportDiagnostic(Diagnostic.Create(ToolDeclaredTwice, null, claimed.Key,
                string.Join(", ", claimed.Select(x => $"{x.ContainingType.ToDisplayString()}.{x.Name}")
                    .OrderBy(x => x, System.StringComparer.Ordinal))));
            ambiguous = true;
        }
        if (ambiguous) return;

        var covered = CoveredKinds(c, B);
        var tools = new List<Gen.Tool>();
        var schemas = new List<Gen.Schema>();
        var entries = new List<CsExpression>();
        var readers = new Dictionary<string, Gen.Reader>(System.StringComparer.Ordinal);
        foreach (var action in actions)
        {
            var model = Build(
                spc, c, models, host, args, pat, catalogue, covered, action, schemas, entries, readers,
                declarations, mode);
            if (model is not null) tools.Add(model);
        }
        if (tools.Count == actions.Count) ProseNobodyPublishes(spc, c);
        if (tools.Count == 0) return;

        var code = Gen.Render(
            host.ContainingNamespace.DeclaredName(), Keyword(host.DeclaredAccessibility), host.Name, patType, B, tools,
            readers.OrderBy(x => x.Key, System.StringComparer.Ordinal).Select(x => x.Value).ToList(), entries, schemas,
            c.GetTypeByMetadataName(McpArgumentsType) is not null);
        spc.AddSource("ApiLite.McpTools.g.cs", code);
    }

    private Gen.Tool? Build(
        SourceProductionContext spc, Compilation c, Dictionary<SyntaxTree, SemanticModel> models,
        INamedTypeSymbol host, INamedTypeSymbol args, ITypeSymbol pat,
        Dictionary<string, Dictionary<string, Declared>> catalogue,
        ImmutableHashSet<string> covered, IMethodSymbol action, List<Gen.Schema> schemas,
        List<CsExpression> entries, Dictionary<string, Gen.Reader> readers, ModelDeclarations declarations,
        AccessMode mode)
    {
        var built = new Dictionary<string, Gen.Reader>(System.StringComparer.Ordinal);
        var attr = action.GetAttributes().First(x => x.ClassName() == ToolAttribute);
        var tool = attr.ConstructorArguments.Length > 0 ? attr.ConstructorArguments[0].Value as string ?? "" : "";
        var where = $"{action.ContainingType.ToDisplayString()}.{action.Name} ([McpTool(\"{tool}\")])";
        if (tool.Length == 0)
        {
            Refuse(spc, where, "the tool name is empty, so no dispatch key exists");
            return null;
        }

        var scopes = new List<Tenancy>();
        var accesses = new List<AccessUse>();
        if (mode != AccessMode.Declared && AccessIgnored(spc, action, where)) return null;
        if (mode == AccessMode.Declared)
        {
            if (ReadAccess(spc, action, where, covered, declarations) is not { } declared) return null;
            accesses = declared;
        }
        else if (mode == AccessMode.Legacy)
        {
            if (ReadScopes(spc, action, where, covered) is not { } legacy) return null;
            scopes = legacy;
        }

        var mask = Named(attr, "Mask") as string ?? "";
        if (mask.Length == 0)
        {
            Refuse(spc, where,
                "no Mask literal. MCP answers an absent row and a denied caller with ONE literal on purpose, so the " +
                "wrapper cannot be emitted without knowing it — REST's own 404/403 messages must not reach MCP");
            return null;
        }

        if (MaskParts(mask, out var maskUnreadable) is not { } maskParts)
        {
            Refuse(spc, where,
                $"the Mask cannot be read: {maskUnreadable}. A '{{' opens a placeholder naming an ARGUMENT this "
                + "wrapper binds, whose value is echoed back to the caller who sent it — write '{argument}', or "
                + "'{argument|alias}' when one value is read from more than one spelling. Nothing else is rendered "
                + "here, and a Mask that names nothing renders as its own bytes");
            return null;
        }
        var maskEchoes = maskParts.Any(x => !x.Echo.IsDefault);

        var entryMask = (Named(attr, "EntryMask") as string ?? "").Trim();
        if (Echoes(entryMask))
        {
            Refuse(spc, where,
                "the EntryMask carries a placeholder. Only the Mask renders one. An entry mask is matched against "
                + "the message the ACTION returned, byte for byte, and passed through when they agree — so a "
                + "placeholder here is never an echo, it is the literal braces the action would have to spell to "
                + "reach it. It would also be a SECOND wording for a refusal the Mask already answers, which is the "
                + "one thing two masks may not become. Write the text the action really produces");
            return null;
        }
        if (entryMask.Length > 0 && entryMask == mask)
        {
            Refuse(spc, where,
                "EntryMask repeats the Mask verbatim. A second mask exists so a tool can answer its WRAPPER-depth "
                + "denial and its ENTRY-depth denial with different literals, each collapsed with the absence at the "
                + "SAME depth. Spelling them alike declares a capability this wrapper would not have and leaves one "
                + "identity relation where two were claimed — drop EntryMask, or give the entry depth its own literal");
            return null;
        }

        var published = new List<string>();
        if (Named(attr, "PublishedRefusals") is ImmutableArray<TypedConstant> declaredPublished
            && !declaredPublished.IsDefault)
            foreach (var entry in declaredPublished.Select(x => x.Value as string ?? ""))
            {
                if (entry.Trim().Length == 0)
                {
                    Refuse(spc, where,
                        "PublishedRefusals declares an entry with no wording. A published refusal exists to TELL a "
                        + "caller who already passed the read gate why the write was refused, so that they can act "
                        + "on it. Blank bytes tell nobody anything, and they would match an error whose message is "
                        + "empty and hand it straight out as though somebody had decided to publish it");
                    return null;
                }
                if (entry == mask)
                {
                    Refuse(spc, where,
                        $"PublishedRefusals repeats the Mask verbatim ({Literal(entry)}). Those are opposite claims "
                        + "about one string: the Mask is the ONE literal an absent row and a denied caller share so "
                        + "that neither can be told from the other, while publishing a refusal deliberately DISCLOSES "
                        + "why it was refused. Declaring the same bytes as both discloses nothing — the answer is the "
                        + "mask either way — while reading at this declaration as though this tool explains itself");
                    return null;
                }
                if (entryMask.Length > 0 && entry == entryMask)
                {
                    Refuse(spc, where,
                        $"PublishedRefusals repeats the EntryMask verbatim ({Literal(entry)}). The entry mask is one "
                        + "half of an identity relation at entry depth — an absent entry and a denied caller answer "
                        + "with it and cannot be told apart — and publishing is the opposite intent: it names a "
                        + "refusal that is meant to be distinguishable. One literal cannot be both, and declaring it "
                        + "twice does not make the tool do two things. Keep it in whichever of the two it really is");
                    return null;
                }
                if (Echoes(entry))
                {
                    Refuse(spc, where,
                        $"PublishedRefusals declares {Literal(entry)}, which carries a placeholder. Only the Mask "
                        + "renders one. A published refusal is matched against the message the ACTION returned, byte "
                        + "for byte, and handed out unchanged when they agree — so a placeholder here is never an "
                        + "echo, it is the literal braces the action would have to spell to reach it, and this entry "
                        + "would publish nothing while reading as though it explained itself");
                    return null;
                }
                if (published.Contains(entry, System.StringComparer.Ordinal))
                {
                    Refuse(spc, where,
                        $"PublishedRefusals declares {Literal(entry)} twice. The list is matched by exact bytes and a "
                        + "second copy can never be reached, so it publishes nothing and only makes the declaration "
                        + "read as though this tool answers two different refusals that happen to be spelt alike");
                    return null;
                }
                published.Add(entry);
            }

        if (OutcomeOk(action.ReturnType) is not { } ok)
        {
            Refuse(spc, where,
                "the action does not return Task<Outcome<T>>. A wrapper reads the domain answer; an action that has " +
                "already sealed its value into an IResult has nothing to read");
            return null;
        }

        if (published.Count > 0 && MaskedRefusals(c, models, action) is { } reachable)
            foreach (var declared in published.Except(reachable))
            {
                Refuse(spc, where,
                    $"PublishedRefusals declares {Literal(declared)}, which this action cannot answer with. Every "
                    + "refusal this action reaches the mask branch by is written in its own body, and none of them "
                    + $"spells that. Reachable here: {List(reachable)}. A published refusal is not a wish about what "
                    + "callers should be told — it names bytes the action really produces, matched exactly, so a "
                    + "literal nothing returns publishes nothing while leaving this declaration claiming the tool "
                    + "explains a refusal it has no way to explain");
                return null;
            }

        // The System.Text.Json context path (ApiLiteJson=stj) needs the context named and registering the OK type; the
        // json.lite path serializes through the codec generated for it and ignores Serialized.
        var json = Named(attr, "Serialized") as INamedTypeSymbol;
        var typeInfo = ok.Name;
        if (!B.UsesJsonLite)
        {
            if (json is null)
            {
                Refuse(spc, where,
                    $"no Serialized context. Migrating a tool onto a REST action ADDS a public endpoint returning " +
                    $"{ok.ToDisplayString()}, which the REST half must serialize AOT-safely — name the " +
                    "JsonSerializerContext here so that cost is stated at this declaration instead of surfacing later as " +
                    "a missing Default.<T> inside generated code");
                return null;
            }
            if (json.GetAttributes().FirstOrDefault(x =>
                    x.ClassName() == "System.Text.Json.Serialization.JsonSerializableAttribute"
                    && x.ConstructorArguments.Length > 0
                    && x.ConstructorArguments[0].Value is INamedTypeSymbol registered
                    && SymbolEqualityComparer.Default.Equals(registered, ok)) is not { } serializable)
            {
                Refuse(spc, where,
                    $"{json.ToDisplayString()} does not register {ok.ToDisplayString()} — add " +
                    $"[JsonSerializable(typeof({ok.Name}))] to it");
                return null;
            }
            typeInfo = Named(serializable, "TypeInfoPropertyName") as string ?? ok.Name;
        }

        if (Named(attr, "View") is not INamedTypeSymbol view)
        {
            Refuse(spc, where, "no View type, so the wrapper has no agent-facing rendering for the OK value");
            return null;
        }
        var renderName = Named(attr, "Render") as string ?? "Render";

        var members = Positional(ok);
        var shapes = new List<(ITypeSymbol[] Types, CsExpression[] Args)>();
        if (members.Length > 0)
            shapes.Add((members.Select(m => m.Type).ToArray(),
                members.Select(m => Cs.Id("__v").Member(m.Name)).ToArray()));
        shapes.Add(([ok], [Cs.Id("__v")]));

        var render = shapes
            .Select(s => (Shape: s, Method: Match(c, view, renderName, s.Types)))
            .FirstOrDefault(x => x.Method is not null);
        if (render.Method is null)
        {
            Refuse(spc, where,
                $"{view.ToDisplayString()} has no static {renderName}(...) able to receive {ok.ToDisplayString()}; " +
                "tried " + string.Join(" and ", shapes.Select(s => $"({string.Join(", ", s.Types.Select(t => t.ToDisplayString()))})")));
            return null;
        }
        var resultArgs = new List<CsExpression>
        {
            Gen.TypeRef(view.ToDisplayString()).Member(render.Method!.Name).Call(render.Shape.Args),
        };

        var structuredName = (Named(attr, "Structured") as string ?? "").Trim();
        if (McpEnvelopeSchema.IsEnvelope(ok))
        {
            if (structuredName.Length > 0)
            {
                Refuse(spc, where,
                    $"{ok.ToDisplayString()} is declared [McpEnvelope] and this tool ALSO names a Structured method. "
                    + "The envelope record IS the wire shape: it is serialized by the JSON codec generated for it, "
                    + "and its outputSchema is emitted from the same declaration. A second, "
                    + "hand-written writer is exactly the drift one declaration exists to remove — drop Structured, "
                    + "or drop [McpEnvelope]");
                return null;
            }
            var settings = new McpSchemaSettings(MapProse.Read(c, MapProse.McpKey), B.IgnoreNames);
            if (McpEnvelopeSchema.Build(c, models, settings, ok, out var schemaError) is not { } schema)
            {
                Refuse(spc, where,
                    $"{ok.ToDisplayString()} is declared [McpEnvelope], so this tool publishes an outputSchema "
                    + $"generated from it, but none can be emitted: {schemaError}");
                return null;
            }
            resultArgs.Add(B.UsesJsonLite
                ? new CsExpression(ExpressionKind.TypeReference, "", Values<CsExpression>.Empty)
                    {
                        Type = Cs.Generic("global::Neemle.JsonLite.JsonCodec", Gen.TypeOf(ok.ToDisplayString())),
                    }.Member("Serialize").Call(Cs.Id("__v"))
                : Gen.TypeRef("System.Text.Json.JsonSerializer").Member("Serialize")
                    .Call(Cs.Id("__v"), Gen.TypeRef(json!.ToDisplayString()).Member("Default").Member(typeInfo)));
            schemas.Add(new Gen.Schema(tool, "{" + schema + "}"));
        }
        else if (structuredName.Length > 0)
        {
            if (Match(c, view, structuredName, render.Shape.Types) is not { } structured)
            {
                Refuse(spc, where,
                    $"{view.ToDisplayString()} has no static {structuredName}(" +
                    string.Join(", ", render.Shape.Types.Select(t => t.ToDisplayString())) +
                    ") to build the structuredContent this tool declares — the machine-readable channel is rendered " +
                    "from the SAME members the text channel is, so the two cannot describe different values");
                return null;
            }
            var written = Gen.TypeRef(view.ToDisplayString()).Member(structured.Name).Call(render.Shape.Args);
            if (structured.ReturnType.SpecialType == SpecialType.System_String)
                resultArgs.Add(written);
            else if (TypedStructured(structured.ReturnType) is not { } value)
            {
                Refuse(spc, where,
                    $"{view.ToDisplayString()}.{structuredName} returns {structured.ReturnType.ToDisplayString()}. A Structured "
                    + "method returns the structuredContent either as a class or record the generated codec writes, or as "
                    + "a string of JSON it wrote itself; a value type or void is neither");
                return null;
            }
            else if (!B.UsesJsonLite)
            {
                Refuse(spc, where,
                    $"{view.ToDisplayString()}.{structuredName} returns {value.ToDisplayString()}, which is written by the "
                    + "codec the json.lite path emits; with ApiLiteJson=stj there is no such codec, so return the JSON as a "
                    + "string or use the json.lite path");
                return null;
            }
            else
                resultArgs.Add(Gen.TypeRef("Neemle.ApiLite.McpStructured").Member("Json").Call(written));
        }

        var auditing = (Named(attr, "Audit") as string ?? "").Trim();
        var declaredAudit = mode == AccessMode.Declared && auditing.Length > 0;
        var stampFrom = (Named(attr, "StampFrom") as string ?? "").Trim();
        CsExpression? stamp = null;
        ITypeSymbol stampTarget = ok;
        if (stampFrom.Length > 0)
        {
            var path = Cs.Id("__v");
            foreach (var step in stampFrom.Split('.').Where(x => x.Trim().Length > 0))
            {
                if (stampTarget.GetMembers().OfType<IPropertySymbol>()
                        .FirstOrDefault(p => p.Name == step.Trim() && !p.IsStatic) is not { } hop)
                {
                    Refuse(spc, where, $"StampFrom '{stampFrom}' does not resolve: {stampTarget.ToDisplayString()} has no property '{step.Trim()}'");
                    return null;
                }
                path = path.Member(hop.Name);
                stampTarget = hop.Type;
            }
            foreach (var id in declaredAudit ? System.Array.Empty<string>() : new[] { B.TenantStampMember, B.ScopeStampMember })
                if (!stampTarget.GetMembers(id).OfType<IPropertySymbol>().Any())
                {
                    Refuse(spc, where,
                        $"StampFrom '{stampFrom}' lands on {stampTarget.ToDisplayString()}, which has no '{id}' — the " +
                        "tenant stamp is derived from the OK value and cannot be guessed");
                    return null;
                }
            stamp = path;
        }

        CsStatement? writeAudit = null;
        var auditEntity = "";
        var auditAction = "";
        if (auditing.Length > 0)
        {
            var split = auditing.IndexOf(' ');
            auditEntity = split < 0 ? "" : auditing.Substring(0, split).Trim();
            auditAction = split < 0 ? "" : auditing.Substring(split + 1).Trim();
            if (auditEntity.Length == 0 || auditAction.Length == 0)
            {
                Refuse(spc, where,
                    $"Audit '{auditing}' is not '<entityType> <action>'. A write's audit record is read back by " +
                    "entity type AND action, so a wrapper cannot record one without the other");
                return null;
            }
            if (declaredAudit)
            {
                if (WriteAuditCall(spc, where, declarations, stamp, stampTarget, auditEntity, auditAction) is not { } call)
                    return null;
                writeAudit = call;
                stamp = null;
            }
            else
            {
                if (stamp is null)
                {
                    Refuse(spc, where,
                        "Audit is declared but StampFrom is not. The audit record is filed against the tenant and the " +
                        "row the write produced, and both come from the same place StampFrom names — use \".\" when the " +
                        "OK value IS that row");
                    return null;
                }
                if (!stampTarget.GetMembers("Id").OfType<IPropertySymbol>().Any())
                {
                    Refuse(spc, where,
                        $"Audit is declared but StampFrom lands on {stampTarget.ToDisplayString()}, which has no 'Id' — " +
                        "an audit record names the entity it is about and that id cannot be guessed");
                    return null;
                }
            }
        }

        var aliases = new Dictionary<string, ImmutableArray<string>>(System.StringComparer.Ordinal);
        if (Named(attr, "Arguments") is ImmutableArray<TypedConstant> declaredAliases && !declaredAliases.IsDefault)
            foreach (var entry in declaredAliases.Select(x => x.Value as string ?? ""))
            {
                var split = entry.IndexOf('=');
                if (split < 0)
                {
                    Refuse(spc, where, $"Arguments entry '{entry}' is not '<parameter> = <alias> | <alias>'");
                    return null;
                }
                var slot = entry.Substring(0, split).Trim();
                var dot = slot.IndexOf('.');
                var parameter = dot < 0 ? slot : slot.Substring(0, dot);
                if (!action.Parameters.Any(p => p.Name == parameter))
                {
                    Refuse(spc, where, $"Arguments entry '{entry}' names parameter '{parameter}', which the action does not declare");
                    return null;
                }
                aliases[slot] = entry.Substring(split + 1).Split('|')
                    .Select(x => x.Trim()).Where(x => x.Length > 0).ToImmutableArray();
            }

        var aliasHints = new Dictionary<string, string>(System.StringComparer.Ordinal);
        if (Named(attr, "AliasHints") is ImmutableArray<TypedConstant> declaredHints && !declaredHints.IsDefault)
            foreach (var entry in declaredHints.Select(x => x.Value as string ?? ""))
            {
                var split = entry.IndexOf('=');
                if (split < 0)
                {
                    Refuse(spc, where,
                        $"AliasHints entry '{entry}' is not '<argument> = <published hint>'. It exists so that ONE "
                        + "parameter read from two spellings can publish a different sentence for each — the "
                        + "[ApiParam] on the parameter describes what the value IS, and this describes what a "
                        + "second spelling of it means");
                    return null;
                }
                var spelling = entry.Substring(0, split).Trim();
                var prose = entry.Substring(split + 1).Trim();
                if (spelling.Length == 0)
                {
                    Refuse(spc, where,
                        $"AliasHints entry '{entry}' names no argument, so there is no spelling for the hint to "
                        + "reach. Name the alias spelling this sentence describes");
                    return null;
                }
                if (prose.Length == 0)
                {
                    Refuse(spc, where,
                        $"AliasHints entry '{entry}' declares an EMPTY hint for '{spelling}'. An alias publishes its "
                        + "OWN sentence or it inherits the [ApiParam] one — declaring blank bytes publishes neither, "
                        + "and a caller reading tools/list would be shown an argument described by nothing");
                    return null;
                }
                if (aliasHints.ContainsKey(spelling))
                {
                    Refuse(spc, where,
                        $"AliasHints declares '{spelling}' twice. One spelling publishes ONE sentence, and which of "
                        + "the two reached tools/list would be decided by declaration order");
                    return null;
                }
                aliasHints[spelling] = prose;
            }
        var aliasHintsUsed = new HashSet<string>(System.StringComparer.Ordinal);

        var requiredArguments = new List<string>();
        if (Named(attr, "Required") is ImmutableArray<TypedConstant> declaredRequired && !declaredRequired.IsDefault)
            foreach (var entry in declaredRequired.Select(x => (x.Value as string ?? "").Trim()))
            {
                if (entry.Length == 0)
                {
                    Refuse(spc, where,
                        "Required declares an entry with no argument name. Every entry names an MCP argument this "
                        + "wrapper binds, which tools/list then publishes as required and which "
                        + $"{ValidationType} refuses the absence of before dispatch");
                    return null;
                }
                if (requiredArguments.Contains(entry, System.StringComparer.Ordinal))
                {
                    Refuse(spc, where,
                        $"Required declares '{entry}' twice. Requiring an argument once already refuses every call "
                        + "that omits it, so the second entry can change nothing and only reads as though two "
                        + "different arguments were meant");
                    return null;
                }
                requiredArguments.Add(entry);
            }
        var requiredUsed = new HashSet<string>(System.StringComparer.Ordinal);

        var requiredGroups = new List<List<string>>();
        var groupedSpellings = new Dictionary<string, int>(System.StringComparer.Ordinal);
        if (Named(attr, "RequiredGroups") is ImmutableArray<TypedConstant> declaredGroups && !declaredGroups.IsDefault)
            foreach (var entry in declaredGroups.Select(x => x.Value as string ?? ""))
            {
                var spellings = entry.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                if (spellings.Count < 2)
                {
                    Refuse(spc, where,
                        $"RequiredGroups entry '{entry}' names {spellings.Count} spelling(s), and a group is what two "
                        + "or more spellings of ONE argument are. The declaration exists to say that a caller must "
                        + "send one of several names for the same value while NEITHER name is required on its own — "
                        + "with one name there is no 'one of', and the thing being declared is simply that the "
                        + "argument is required. Write it as 'first | second', or declare it with Required");
                    return null;
                }
                var index = requiredGroups.Count;
                foreach (var spelling in spellings)
                {
                    if (!groupedSpellings.TryGetValue(spelling, out var already))
                    {
                        groupedSpellings[spelling] = index;
                        continue;
                    }
                    Refuse(spc, where, already == index
                        ? $"RequiredGroups entry '{entry}' names '{spelling}' twice. A group is a SET of spellings "
                          + "for one value, and repeating one cannot make the obligation any stronger — it only "
                          + "reads as though two different arguments were meant"
                        : $"RequiredGroups names '{spelling}' in two different groups. A spelling belongs to the one "
                          + "argument it is a name for, so it can be satisfied by that argument's other spellings "
                          + "and no others — being in two groups would make the same value answer two obligations "
                          + "and hide whichever one it was not meant for");
                    return null;
                }
                if (requiredArguments.FirstOrDefault(x => spellings.Contains(x, System.StringComparer.Ordinal))
                    is { Length: > 0 } overlap)
                {
                    Refuse(spc, where,
                        $"'{overlap}' is named by BOTH Required and RequiredGroups. Those publish opposite things: "
                        + "Required puts the spelling in tools/list's 'required' list, and a group deliberately puts "
                        + "NEITHER of its spellings there because the obligation belongs to the group. A caller "
                        + "reading the schema would be told the argument is mandatory while the server accepts the "
                        + "alias instead — declare one or the other");
                    return null;
                }
                requiredGroups.Add(spellings);
            }
        var groupAnchors = new HashSet<string>(System.StringComparer.Ordinal);

        var malformed = new Dictionary<string, string>(System.StringComparer.Ordinal);
        if (Named(attr, "Malformed") is ImmutableArray<TypedConstant> declaredMalformed && !declaredMalformed.IsDefault)
            foreach (var entry in declaredMalformed.Select(x => x.Value as string ?? ""))
            {
                var split = entry.IndexOf('=');
                if (split < 0)
                {
                    Refuse(spc, where, $"Malformed entry '{entry}' is not '<parameter> = <refusal literal>'");
                    return null;
                }
                var slot = entry.Substring(0, split).Trim();
                var dot = slot.IndexOf('.');
                var parameter = dot < 0 ? slot : slot.Substring(0, dot);
                if (!action.Parameters.Any(p => p.Name == parameter))
                {
                    Refuse(spc, where, $"Malformed entry '{entry}' names parameter '{parameter}', which the action does not declare");
                    return null;
                }
                var literal = entry.Substring(split + 1).Trim();
                if (literal.Length == 0)
                {
                    Refuse(spc, where,
                        $"Malformed entry '{entry}' declares an EMPTY refusal literal. A caller whose own value could "
                        + "not be read is told what was wrong with it or nothing is declared here at all");
                    return null;
                }
                if (Echoes(literal))
                {
                    Refuse(spc, where,
                        $"Malformed entry '{entry}' carries a placeholder. Only the Mask renders one — this literal "
                        + "is emitted the moment the binding fails, while the wrapper is still reading its arguments "
                        + "and before the value it would name has been bound, so the caller would be handed the "
                        + "braces themselves. A caller whose own value could not be READ is told so in fixed words");
                    return null;
                }
                if (literal == entryMask)
                {
                    Refuse(spc, where,
                        $"Malformed entry '{entry}' repeats the EntryMask verbatim. The entry mask is one half of an "
                        + "identity relation — an absent row and a denied caller at that depth answer with it and "
                        + "cannot be told apart. A caller whose own argument could not be read would be handed the "
                        + "same bytes, making a typo indistinguishable from a row that is missing or forbidden, which "
                        + "is the enumeration oracle the masking exists to close");
                    return null;
                }
                if (literal == mask)
                {
                    Refuse(spc, where,
                        $"Malformed entry '{entry}' repeats the Mask verbatim. The two answer opposite questions: the "
                        + "Mask is the ONE literal an absent row and a denied caller share so neither can be told from "
                        + "the other, while this literal is a verdict on the caller's own argument, reached before any "
                        + "row is looked at. Spelling them the same way reports a caller's typo as an authorization "
                        + "failure, which is exactly the confusion a per-argument literal exists to remove");
                    return null;
                }
                if (published.Contains(literal, System.StringComparer.Ordinal))
                {
                    Refuse(spc, where,
                        $"Malformed entry '{entry}' repeats a PublishedRefusals literal verbatim. Both reach the "
                        + "caller as text, so spelling them alike makes a value this wrapper could not READ "
                        + "indistinguishable from a gate that refused to WRITE — the first is a verdict on the "
                        + "caller's own argument, reached before any row is looked at, and the second is a verdict "
                        + "on a row the caller was allowed to see. They demand different responses, which is the "
                        + "only reason either one is spelt out rather than masked");
                    return null;
                }
                malformed[slot] = literal;
            }
        var malformedUsed = new HashSet<string>(System.StringComparer.Ordinal);

        var bindings = new List<CsStatement[]>();
        var bodyChecks = new List<CsStatement>();
        var notes = new List<Diagnostic>();
        var callArgs = new List<CsExpression>();
        var boundNames = new List<Bound>();
        var helpers = new SortedSet<string>(System.StringComparer.Ordinal);
        var slots = new Dictionary<string, (string Expr, string Helper, bool Optional)>(System.StringComparer.Ordinal);

        string? Bindable(string slot, ITypeSymbol type, string defaultName, string? hint = null, Binder? forced = null)
        {
            var reading = forced ?? BinderFor(type);
            if (reading is null && ShapeSetElement(type) is { } shapeElement)
            {
                if (ShapeReader(spc, where, slot, shapeElement, built, []) is not { } elementReader) return null;
                reading = new Binder(
                    "TryShapeSet", "array", true, true,
                    TypeArg: shapeElement.ToDisplayString(), Extra: [Cs.Id(elementReader)]);
                helpers.Add("TryShapeSetAt");
            }
            if (reading is not { } binder) return null;
            if (binder is { Optional: true, Guard: false } && IsOptionalGuid(type) && malformed.ContainsKey(slot))
                binder = new Binder("TryGuid", "string", true, true);
            var names = aliases.TryGetValue(slot, out var listed) ? listed : ImmutableArray.Create(defaultName);
            foreach (var n in names)
            {
                var published = hint;
                if (aliasHints.TryGetValue(n, out var spelt))
                {
                    if (names.Length == 1)
                    {
                        Refuse(spc, where,
                            $"AliasHints gives '{n}' its own hint, but '{n}' is the ONLY spelling parameter "
                            + $"'{slot}' is read from, so there is no second sentence for it to differ from. An "
                            + "argument's published hint is the [ApiParam] description on the parameter it binds — "
                            + "declaring it here as well would put one sentence in two places and let them drift");
                        return null;
                    }
                    if (spelt == hint)
                    {
                        Refuse(spc, where,
                            $"AliasHints gives '{n}' the sentence its parameter's [ApiParam] already publishes, "
                            + "character for character. An alias inherits that description when it declares none, "
                            + "so this entry changes nothing while reading as though the two spellings were "
                            + "described differently — drop it, or say what this spelling means that the other "
                            + "does not");
                        return null;
                    }
                    published = spelt;
                    aliasHintsUsed.Add(n);
                }

                var isRequired = !binder.Optional;
                if (groupedSpellings.ContainsKey(n)) isRequired = false;
                else if (requiredArguments.Contains(n, System.StringComparer.Ordinal))
                {
                    if (isRequired)
                    {
                        Refuse(spc, where,
                            $"Required names '{n}', which parameter '{slot}' already binds as required — its type "
                            + "is not nullable, so the wrapper refuses a value it cannot read and tools/list "
                            + "already publishes the argument as required. The declaration adds nothing, and a "
                            + "reader would take it for the reason the argument is required rather than a restatement");
                        return null;
                    }
                    isRequired = true;
                    requiredUsed.Add(n);
                }

                boundNames.Add(new Bound(
                    slot, n, binder.Catalogue, isRequired, binder.BareString, published, binder.Guard, binder.Schema,
                    binder.ArrayValues,
                    binder.ObjectValues));
            }
            helpers.Add(binder.Helper);

            var index = bindings.Count;
            var local = $"__k{index}";
            if (binder.Guard)
            {
                if (names.Length != 1)
                {
                    Refuse(spc, where,
                        $"'{slot}' is bound through {binder.Helper}, which refuses a malformed value with its own " +
                        $"wording rather than returning null, and that shape cannot be tried against {names.Length} " +
                        "alias spellings in turn — declare exactly one name for it");
                    return null;
                }
                var call = Args.Member(binder.Helper);
                if (binder.TypeArg is { } typeArg) call = Gen.Generic(call, Gen.TypeOf(typeArg));
                CsExpression Call(CsExpression last) =>
                    call.Call(new[] { Cs.Id("__a"), Cs.Literal(names[0]) }
                        .Concat(binder.Extra ?? [])
                        .Append(Gen.OutVar(local))
                        .Append(last)
                        .ToArray());
                CsStatement guarded;
                if (malformed.TryGetValue(slot, out var declared))
                {
                    malformedUsed.Add(slot);
                    guarded = Guard(Gen.Not(Call(Gen.Out(Cs.Id("_")))), Cs.Return(ToolError(
                        Cs.Literal(declared), Envelope(ErrorKind("Validation"), Cs.Literal(declared)))));
                }
                else
                    guarded = Guard(Gen.Not(Call(Gen.OutVar($"__g{index}"))),
                        Cs.Return(ToolError(Cs.Id($"__g{index}"))));
                bindings.Add([guarded]);
                slots[slot] = (local, binder.Helper, true);
                return local;
            }

            var read = Cs.Var(local, Gen.FirstOf(names
                .Select(n => Args.Member(binder.Helper).Call(Cs.Id("__a"), Cs.Literal(n)))
                .ToList()));
            if (binder.Optional)
            {
                bindings.Add([read]);
                slots[slot] = (local, binder.Helper, true);
                return local;
            }
            var bound = $"__b{index}";
            CsExpression refusal;
            var unfailable = Unfailable(binder);
            if (unfailable && malformed.ContainsKey(slot))
            {
                Refuse(spc, where,
                    $"Malformed declares a refusal literal for '{slot}', which this wrapper binds through "
                    + $"{ArgsType}.{binder.Helper}. That binder reads the ONE JSON kind "
                    + $"{ValidationType}.ValidateKinds already admits for a '{binder.Catalogue}' argument and parses "
                    + "nothing afterwards, and this argument is published REQUIRED, so ValidateRequired has already "
                    + "refused both its absence and a JSON null. Every value that survives to the binder therefore "
                    + "binds: the branch this literal would answer from cannot be taken, and a refusal no caller can "
                    + "be shown is a promise nothing keeps. The binders that CAN still fail here are the ones that "
                    + $"parse a kind {ValidationType} admits — {ArgsType}.GidN, {ArgsType}.IntN and "
                    + $"{ArgsType}.DblN. A value this wrapper CAN read but the action will not accept — an empty "
                    + "string, a blank one — is the action's verdict to word, in the action");
                return null;
            }
            if (malformed.TryGetValue(slot, out var own))
            {
                malformedUsed.Add(slot);
                refusal = ToolError(Cs.Literal(own), Envelope(ErrorKind("Validation"), Cs.Literal(own)));
            }
            else
            {
                if (maskEchoes)
                {
                    Refuse(spc, where,
                        $"'{slot}' is a REQUIRED argument whose bind failure is answered with the Mask, and this "
                        + "tool's Mask echoes an argument. That refusal is emitted while the wrapper is still "
                        + "reading its arguments, so the value the Mask names may not have been bound yet and the "
                        + "caller would be handed the placeholder text itself. "
                        + (unfailable
                            ? $"Drop the echo from the Mask: this argument binds through {ArgsType}.{binder.Helper}, "
                              + "which cannot fail behind the pre-dispatch validators, so a Malformed literal here "
                              + "would be refused as a diagnostic no caller can be shown"
                            : "Declare a Malformed literal for this argument — an unreadable value and a masked row "
                              + "are different verdicts and this is the declaration that keeps them apart — or drop "
                              + "the echo from the Mask"));
                    return null;
                }
                refusal = ToolError(Cs.Literal(mask));
            }
            bindings.Add([read, Guard(Gen.IsNot(Cs.Id(local), Gen.Capture(bound)), Cs.Return(refusal))]);
            slots[slot] = (bound, binder.Helper, false);
            return bound;
        }

        IParameterSymbol? requestToken = null;
        foreach (var p in action.Parameters)
        {
            var carriesUser = Carries(p, CurrentUserAttribute);
            var carriesPat = Carries(p, CurrentPatAttribute);

            if (carriesUser && carriesPat)
            {
                Refuse(spc, where,
                    $"parameter '{p.Name}' carries BOTH [CurrentUser] and [CurrentPat]. Those are two different "
                    + "values the wrapper holds side by side — the id of the user this call acts as, and the token "
                    + "that authenticated it — and one parameter cannot be bound from both");
                return null;
            }

            if (carriesUser)
            {
                if (p.Type.ToDisplayString() != "System.Guid")
                {
                    Refuse(spc, where, $"the [CurrentUser] parameter '{p.Name}' is {p.Type.ToDisplayString()}; MCP carries the caller as a Guid");
                    return null;
                }
                callArgs.Add(Cs.Id("__uid"));
                continue;
            }

            if (carriesPat)
            {
                if (!SymbolEqualityComparer.Default.Equals(p.Type, pat))
                {
                    Refuse(spc, where,
                        $"the [CurrentPat] parameter '{p.Name}' is {p.Type.ToDisplayString()}, but the wrapper holds "
                        + $"the authenticated token as {pat.ToDisplayString()} — the type the host's 'Audit' member "
                        + "declares — and hands that over unchanged. It does not read a member out of it: which "
                        + "member a write needs is the action's decision, and a wrapper projecting one would decide "
                        + "it silently for every action that asks");
                    return null;
                }
                callArgs.Add(Cs.Id("__pat"));
                continue;
            }

            // The token of the request is a role the framework fills (ParameterRoles): the wrapper holds one, so it is
            // handed to the parameter wherever it stands, and it is never an argument a caller sends or a schema lists.
            if (ParameterRoles.IsRequestToken(p))
            {
                if (requestToken is not null)
                {
                    Refuse(spc, where,
                        $"the action declares more than one CancellationToken parameter ('{requestToken.Name}' and "
                        + $"'{p.Name}'). The wrapper holds one token, the abort token of the request, and a second "
                        + "parameter would be handed the same one: declare it once");
                    return null;
                }
                requestToken = p;
                callArgs.Add(Cs.Id("__ct"));
                continue;
            }

            if (BinderFor(p.Type) is not null || ShapeSetElement(p.Type) is not null)
            {
                var prose = ApiParams.Read(p);
                if (prose?.DescriptionError is { } unrenderable)
                {
                    Refuse(spc, where,
                        $"the [ApiParam] description on parameter '{p.Name}' cannot be rendered: {unrenderable}. "
                        + "The description IS this argument's published hint — a placeholder left unresolved "
                        + "would reach the caller as its own braces in tools/list");
                    return null;
                }
                if (Bindable(p.Name, p.Type, p.Name, prose?.Description) is not { } scalar) return null;
                callArgs.Add(Cs.Id(scalar));
                continue;
            }

            if (ClearableRefusal(p.Type) is { } unclearable)
            {
                Refuse(spc, where, $"parameter '{p.Name}' is {p.Type.ToDisplayString()}: {unclearable}");
                return null;
            }

            if (SetRefusal(p.Type) is { } unreadableElement)
            {
                Refuse(spc, where, $"parameter '{p.Name}' is {p.Type.ToDisplayString()}: {unreadableElement}");
                return null;
            }

            if (BodyShapeOf(p.Type) is { } shape && Positional(shape) is { Length: > 0 } fields)
            {
                var parts = new List<CsExpression>();
                foreach (var field in fields)
                {
                    if (ConfiguredMapContainer.Marks(field) is { } shaped)
                    {
                        if (MapArgument(spc, where, p.Name, shape, shaped, MapProse.Read(c, MapProse.McpKey)) is not { } container) return null;
                        if (Bindable($"{p.Name}.{field.Name}", field.Type, Casing.Camel(field.Name), null, container)
                            is not { } mapped) return null;
                        parts.Add(McpEnvelopeSchema.Unwrap(field.Type).Target.OriginalDefinition.ToDisplayString() == McpEnvelopeSchema.ConfiguredFieldMapType
                            ? new CsExpression(ExpressionKind.Cast, "", new Values<CsExpression>(new[] { (CsExpression)Cs.Id(mapped) }))
                            {
                                Type = Gen.TypeOf(McpEnvelopeSchema.ConfiguredFieldMapType + "?"),
                            }
                            : Cs.Id(mapped));
                        continue;
                    }

                    if (BinderFor(field.Type) is null && ShapeSetElement(field.Type) is null)
                    {
                        Refuse(spc, where,
                            $"parameter '{p.Name}' is the body shape {shape.ToDisplayString()}, whose member "
                            + $"'{field.Name}' is {field.Type.ToDisplayString()} — a body is bound member by member "
                            + "from the SAME argument vocabulary a scalar is, and "
                            + (ClearableRefusal(field.Type) ?? SetRefusal(field.Type) ?? "that type has no binder"));
                        return null;
                    }
                    if (MemberProse(spc, where, p.Name, shape, field) is not { } read) return null;
                    if (Bindable($"{p.Name}.{field.Name}", field.Type, Casing.Camel(field.Name), read.Hint)
                        is not { } part) return null;
                    parts.Add(Cs.Id(part));
                }
                callArgs.Add(ValidatedBody(
                    notes, c, p, tool, shape, callArgs.Count,
                    Gen.New(Gen.TypeOf(shape.ToDisplayString()), parts.ToArray()), bodyChecks));
                continue;
            }

            Refuse(spc, where,
                $"parameter '{p.Name}' is {p.Type.ToDisplayString()}, which is neither an argument this wrapper can "
                + "bind (Guid, string, int, double, bool, DateTime?, a set of strings, a set of Guids or a "
                + $"{ClearableType.Replace("<T>", "<Guid>")}/{ClearableType.Replace("<T>", "<int>")}, each "
                + "optionally nullable) nor a positional body shape whose members are, and it is not marked "
                + "[CurrentUser] or [CurrentPat]");
            return null;
        }

        foreach (var slot in malformed.Keys.Except(malformedUsed)
                     .OrderBy(x => x, System.StringComparer.Ordinal))
        {
            Refuse(spc, where,
                $"Malformed declares a refusal literal for '{slot}', but no binding in this wrapper can ever return "
                + "it. An OPTIONAL argument binds an absent value and an unreadable one to the SAME null and the "
                + "action decides between them, so there is no refusal here to word — the one exception is an "
                + "optional Guid, where this declaration is itself the request to read the argument strictly, and "
                + "this slot is not one. Otherwise the slot is not bound as an argument at all. A diagnostic no "
                + "caller can be shown is not a diagnostic, and leaving it declared claims a behaviour the wrapper "
                + "does not have");
            return null;
        }

        foreach (var spelling in aliasHints.Keys.Except(aliasHintsUsed)
                     .OrderBy(x => x, System.StringComparer.Ordinal))
        {
            Refuse(spc, where,
                $"AliasHints describes '{spelling}', which this wrapper binds no argument from, so the sentence "
                + "reaches no caller: tools/list never advertises that spelling and a call carrying it is refused "
                + $"as an unknown argument before dispatch. This wrapper binds: {List(boundNames.Select(x => x.Argument))}");
            return null;
        }

        foreach (var argument in requiredArguments.Except(requiredUsed))
        {
            Refuse(spc, where,
                $"Required names '{argument}', which this wrapper binds no argument from. A required argument is "
                + "one a caller must send and this server refuses the absence of, so naming a spelling nothing "
                + "reads would publish an obligation no value can satisfy — every call would be refused for want "
                + $"of an argument that goes nowhere. This wrapper binds: {List(boundNames.Select(x => x.Argument))}");
            return null;
        }

        var slotOfArgument = new Dictionary<string, string>(System.StringComparer.Ordinal);
        foreach (var bound in boundNames) slotOfArgument[bound.Argument] = bound.Slot;

        foreach (var group in requiredGroups)
        {
            if (group.FirstOrDefault(x => !slotOfArgument.ContainsKey(x)) is { Length: > 0 } unbound)
            {
                Refuse(spc, where,
                    $"RequiredGroups names '{unbound}', which this wrapper binds no argument from. A group says a "
                    + "caller must send one of several spellings of the SAME value, so every spelling in it has to "
                    + "be one this wrapper actually reads — a name nothing binds is advertised by nothing and "
                    + "refused before dispatch as an unknown argument, so it could satisfy the obligation for "
                    + $"nobody. This wrapper binds: {List(boundNames.Select(x => x.Argument))}");
                return null;
            }

            var parameters = group.Select(x => slotOfArgument[x]).Distinct(System.StringComparer.Ordinal)
                .OrderBy(x => x, System.StringComparer.Ordinal).ToList();
            if (parameters.Count > 1)
            {
                Refuse(spc, where,
                    $"RequiredGroups puts {List(group)} in one group, but they are read from {parameters.Count} "
                    + $"DIFFERENT parameters ({List(parameters)}). A group is the set of SPELLINGS one value is "
                    + "read from — that is what makes any one of them satisfy the obligation, because whichever "
                    + "the caller sends lands in the same slot. Spellings of different parameters are different "
                    + "arguments, and requiring 'one of' them would let a caller satisfy one by sending the other. "
                    + "Declare each argument with Required, or alias them into one parameter");
                return null;
            }

            var spelt = boundNames.Where(x => x.Slot == parameters[0]).Select(x => x.Argument).ToList();
            if (spelt.FirstOrDefault(x => !group.Contains(x, System.StringComparer.Ordinal))
                is { Length: > 0 } uncovered)
            {
                Refuse(spc, where,
                    $"RequiredGroups declares {List(group)} as a group, but parameter '{parameters[0]}' is also "
                    + $"read from '{uncovered}'. A caller who sends only that spelling binds the value and would "
                    + "still be refused for omitting the group, because nothing but the named spellings satisfies "
                    + "it — the obligation and the binding would disagree about what counts as having sent the "
                    + $"argument. Name every spelling of '{parameters[0]}': {List(spelt)}");
                return null;
            }

            groupAnchors.Add(spelt[0]);
        }

        CsExpression maskValue = Cs.Literal(mask);
        if (maskEchoes)
        {
            var rendered = new List<CsExpression>();
            foreach (var part in maskParts)
            {
                if (part.Echo.IsDefault)
                {
                    rendered.Add(Cs.Literal(part.Text));
                    continue;
                }
                var reads = new List<CsExpression>();
                foreach (var named in part.Echo)
                {
                    if (!slots.TryGetValue(named, out var echoed))
                    {
                        Refuse(spc, where,
                            $"the Mask echoes '{named}', which this wrapper binds no argument from. A mask echoes "
                            + "the caller's OWN input and nothing else: what it names is resolved against the "
                            + "arguments this wrapper binds, so no value read from a row is even in scope where the "
                            + "echo is emitted — that is what stops a mask meant to hide whether a row exists from "
                            + $"handing back what the row said. This wrapper binds: {List(slots.Keys)}");
                        return null;
                    }
                    if (echoed.Helper != "Str")
                    {
                        Refuse(spc, where,
                            $"the Mask echoes '{named}', which this wrapper binds through {echoed.Helper}. An echo "
                            + "hands back the text the caller sent, spelt as they sent it — that is the whole reason "
                            + "for showing it, because the value they are being told about is the one that resolved "
                            + "to nothing. A binding that PARSES its argument would echo this server's rendering of "
                            + "the value rather than the caller's, and one that failed to parse would echo nothing "
                            + "at all, which is the case an echo exists for");
                        return null;
                    }
                    reads.Add(Cs.Id(echoed.Expr));
                }
                rendered.Add(Args.Member(EchoHelper).Call(Gen.FirstOf(reads)));
            }
            maskValue = Gen.Sum(rendered);
            helpers.Add(EchoHelper);
        }

        foreach (var helper in helpers)
            if (args.GetMembers(helper).Length == 0)
            {
                Refuse(spc, where,
                    $"{ArgsType} declares no member named '{helper}', which this wrapper's argument binding calls by "
                    + "that fully-qualified name. The reading of an MCP argument has exactly one implementation, in "
                    + "the runtime library, so a wrapper cannot quietly grow a second one on a host");
                return null;
            }

        var denying = (Named(attr, "AuditDenial") as string ?? "").Trim();
        var denialEntity = "";
        var denialOperation = "";
        var denialTenantExpr = "";
        var denialFacts = Gen.Collection();
        if (denying.Length > 0)
        {
            var split = denying.IndexOf(' ');
            denialEntity = split < 0 ? "" : denying.Substring(0, split).Trim();
            denialOperation = split < 0 ? "" : denying.Substring(split + 1).Trim();
            if (denialEntity.Length == 0 || denialOperation.Length == 0)
            {
                Refuse(spc, where,
                    $"AuditDenial '{denying}' is not '<entityType> <operation>'. A refused caller's audit row is read "
                    + "back by entity type AND by the operation that was refused — the row's own action is always "
                    + "'denied', so an operation label is the only thing that says WHICH gate said no");
                return null;
            }
            if (host.GetMembers("AuditDenial").Length == 0)
            {
                Refuse(spc, where,
                    $"{host.ToDisplayString()} declares no 'AuditDenial' member, but this tool asks the wrapper to "
                    + "record a refused caller. The row carries the MCP actor triple — agent, MCP, and the "
                    + "authenticated token's id — which only the host can state, so the wrapper hands it the token "
                    + "rather than deciding for itself");
                return null;
            }
            var denialRows = DeclaredDenialRows(host);
            if (denialRows.Count == 0)
            {
                NoDenialRow(spc, where, tool, denialEntity, host.ToDisplayString(),
                    $"its 'AuditDenial' member carries no [{DenialRowsAttribute}], so the host declares NO entity "
                    + "type it can build a denial row for. A hook that answers every entity type is a hook that "
                    + "answers none of them: the row's shape — which tenant it is filed against, which metadata it "
                    + "carries — differs per entity, so an undeclared type reaches a body with no arm for it. "
                    + $"Declare [{DenialRowsAttribute}({Quoted(denialEntity)})] on that member, beside the arm that "
                    + "builds the row");
                return null;
            }
            if (!denialRows.Contains(denialEntity))
            {
                NoDenialRow(spc, where, tool, denialEntity, host.ToDisplayString(),
                    $"its 'AuditDenial' member declares a denial-row shape for {List(denialRows)} and NOT for "
                    + $"'{denialEntity}'. The refusal this tool asks to be recorded would reach a hook with no arm "
                    + "for that entity, and a caller who was DENIED would be answered as though their request had "
                    + "been malformed — on the masked path, where absence and denial are meant to be one answer. "
                    + $"Add '{denialEntity}' to that [{DenialRowsAttribute}] and the arm that builds its row, or "
                    + "declare AuditDenial for an entity the host already records");
                return null;
            }

            var tenant = (Named(attr, "DenialTenant") as string ?? "").Trim();
            if (tenant.Length == 0)
            {
                Refuse(spc, where,
                    "AuditDenial is declared but DenialTenant is not. A denial row is filed against a tenant like "
                    + "every other activity row, and a refused call has no OK value to read one from — name the "
                    + "argument the tenant comes from");
                return null;
            }
            if (!slots.TryGetValue(tenant, out var tenantSlot))
            {
                Refuse(spc, where,
                    $"DenialTenant names '{tenant}', which this wrapper binds no argument from. The tenant reaches "
                    + $"the denial row through the SAME binding the action is called with. This wrapper binds: "
                    + List(slots.Keys));
                return null;
            }
            if (tenantSlot.Helper != "GidN" || tenantSlot.Optional)
            {
                Refuse(spc, where,
                    $"DenialTenant names '{tenant}', which this wrapper binds through {tenantSlot.Helper} as an "
                    + "OPTIONAL value. A tenant is a required Guid: an audit row filed against nothing is filed "
                    + "against every tenant at once, and a denial the tenant owner cannot find is not an audit event");
                return null;
            }
            denialTenantExpr = tenantSlot.Expr;

            var facts = new List<CsExpression>();
            if (Named(attr, "DenialFacts") is ImmutableArray<TypedConstant> declaredFacts && !declaredFacts.IsDefault)
                foreach (var entry in declaredFacts.Select(x => x.Value as string ?? ""))
                {
                    var at = entry.IndexOf('=');
                    if (at < 0)
                    {
                        Refuse(spc, where, $"DenialFacts entry '{entry}' is not '<metadata key> = <parameter>'");
                        return null;
                    }
                    var key = entry.Substring(0, at).Trim();
                    var from = entry.Substring(at + 1).Trim();
                    if (key.Length == 0)
                    {
                        Refuse(spc, where,
                            $"DenialFacts entry '{entry}' declares an EMPTY metadata key. A fact nobody can read the "
                            + "row back by is not a fact");
                        return null;
                    }
                    if (!slots.TryGetValue(from, out var fact))
                    {
                        Refuse(spc, where,
                            $"DenialFacts entry '{entry}' takes '{key}' from '{from}', which this wrapper binds no "
                            + $"argument from. This wrapper binds: {List(slots.Keys)}");
                        return null;
                    }
                    if (fact.Helper != "Str")
                    {
                        Refuse(spc, where,
                            $"DenialFacts entry '{entry}' takes '{key}' from '{from}', which this wrapper binds "
                            + $"through {fact.Helper}. A denial row's metadata is text the caller sent, recorded as "
                            + "the caller spelt it — rendering some other shape into text here would put a value in "
                            + "the audit log that no argument ever carried");
                        return null;
                    }
                    facts.Add(Gen.Tuple(Cs.Literal(key), Cs.Id(fact.Expr)));
                }
            if (facts.Count > 0) denialFacts = Gen.Collection(facts.ToArray());
        }
        else if ((Named(attr, "DenialTenant") as string ?? "").Trim().Length > 0
                 || (Named(attr, "DenialFacts") is ImmutableArray<TypedConstant> orphaned && !orphaned.IsDefault
                     && orphaned.Length > 0))
        {
            Refuse(spc, where,
                "DenialTenant or DenialFacts is declared without AuditDenial, so no denial row is ever written and "
                + "neither is read by anything. Declare AuditDenial, or remove them — a wrapper that carries the "
                + "shape of an audit event it never records reads as though refused callers are recorded here");
            return null;
        }

        CsExpression ScopeText(string argument) =>
            Gen.TypeRef("System.Convert").Member("ToString").Call(
                Cs.Id(slots[boundNames.First(x => x.Argument == argument).Slot].Expr),
                Gen.TypeRef("System.Globalization.CultureInfo").Member("InvariantCulture"));

        var scopeEntries = new List<CsStatement>();
        var scopeArguments = new List<string>();
        var tenantUses = new List<TenantUse>();
        var scopeUses = new List<TenantUse>();
        foreach (var scope in scopes)
        {
            if (scope.Class == ResolvedClass && !boundNames.Any(x => x.Argument == scope.IdArg && slots.ContainsKey(x.Slot)))
            {
                spc.ReportDiagnostic(Diagnostic.Create(
                    ScopeIdArgUndeclared, null, where, scope.IdArg, List(boundNames.Select(x => x.Argument))));
                return null;
            }

            var scopeTenantExpr = Cs.Literal(null);
            var scopeScopeExpr = Cs.Literal(null);
            var scopeIdExpr = Cs.Literal(null);
            foreach (var (declaredName, role) in new[] { (scope.TenantArg, "TenantArg"), (scope.ScopeArg, "ScopeArg") })
            {
                if (declaredName.Length == 0) continue;
                if (!boundNames.Any(x => x.Argument == declaredName && slots.ContainsKey(x.Slot)))
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        ScopeArgUndeclared, null, where, role, declaredName, List(boundNames.Select(x => x.Argument))));
                    return null;
                }
                scopeArguments.Add(declaredName);
                if (role == "TenantArg")
                {
                    scopeTenantExpr = ScopeText(declaredName);
                    var held = slots[boundNames.First(x => x.Argument == declaredName).Slot];
                    if (tenantUses.All(x => x.Argument != declaredName))
                        tenantUses.Add(new TenantUse(declaredName, scopeTenantExpr, held.Helper, held.Optional));
                }
                else
                {
                    scopeScopeExpr = ScopeText(declaredName);
                    var held = slots[boundNames.First(x => x.Argument == declaredName).Slot];
                    if (scopeUses.All(x => x.Argument != declaredName))
                        scopeUses.Add(new TenantUse(declaredName, scopeScopeExpr, held.Helper, held.Optional));
                }
            }
            if (scope.Class == ResolvedClass)
            {
                scopeIdExpr = ScopeText(scope.IdArg);
                scopeArguments.Add(scope.IdArg);
            }

            var admission = $"__admission{scopeEntries.Count}";
            var admitted = Cs.Await(Cs.Id("AdmitTenancy").Call(
                Cs.Id(Scope), Cs.Id("__id"), Cs.Id("__uid"),
                Gen.TypeRef("Neemle.ApiLite.McpTenancyClass").Member(scope.Class),
                scopeTenantExpr, scopeScopeExpr,
                scope.Kind.Length > 0 ? Cs.Literal(scope.Kind) : Cs.Literal(null),
                scopeIdExpr));
            scopeEntries.Add(Guard(Gen.Is(admitted, Gen.Capture(admission)), Cs.Return(Cs.Id(admission))));
        }

        DeclaredPlan? declaredPlan = null;
        if (accesses.Count > 0)
        {
            if (PlanAccess(spc, where, accesses, declarations, slots, boundNames, ScopeText) is not { } planned)
                return null;
            declaredPlan = planned;
            scopeEntries.AddRange(planned.Resolves);
            scopeArguments.AddRange(planned.Uses.Select(x => x.Argument));
        }

        var register = $"{host.ToDisplayString()}.{CatalogueField}";
        var described = (Named(attr, "Description") as string ?? "").Trim();
        var handWritten = catalogue.TryGetValue(tool, out var declaredArgs);

        if (described.Length > 0 && handWritten)
        {
            Disagree(spc, where,
                $"'{tool}' is declared TWICE: this attribute carries a Description, so the generator emits the "
                + $"tool's whole catalogue entry, and {register} still hand-declares it as well. tools/list would "
                + $"advertise '{tool}' twice, with two descriptions and two argument lists, and whichever the "
                + "merge happened to keep would decide the published contract. Delete the hand-written entry — "
                + "its description belongs in this Description and each argument's prose on the parameter it "
                + "describes, as [ApiParam]");
            return null;
        }
        if (described.Length == 0 && !handWritten)
        {
            Disagree(spc, where,
                $"'{tool}' is declared NOWHERE: this attribute carries no Description, so the generator emits no "
                + $"catalogue entry, and {register} does not hand-declare it either. tools/list never advertises "
                + "it, and McpArgumentValidation finds no declaration to enforce, so every argument this wrapper "
                + "binds would reach dispatch unchecked — or never be sent at all. Write the Description here, or "
                + "restore the hand-written entry");
            return null;
        }

        bool Carried(string argument) =>
            handWritten
                ? declaredArgs!.TryGetValue(argument, out var published) && published.Required
                : groupedSpellings.ContainsKey(argument)
                  || boundNames.Any(x => x.Argument == argument && x.Required);
        var carried = scopeArguments.Any(Carried);
        var absent = scopes.Select(x => x.AbsentReason).Concat(accesses.Select(x => x.AbsentReason))
            .FirstOrDefault(x => x.Length > 0) ?? "";
        if (scopeArguments.Count > 0 && !carried && absent.Length == 0)
        {
            spc.ReportDiagnostic(Diagnostic.Create(ScopeNotCarried, null, where, List(scopeArguments.Distinct())));
            return null;
        }
        if (carried && absent.Length > 0)
        {
            spc.ReportDiagnostic(Diagnostic.Create(
                ScopeShape, null, where,
                "AbsentReason is declared, but a model argument is published required, so every call carries an id and there is no absent case to explain"));
            return null;
        }

        if (described.Length == 0
            && (requiredArguments.Count > 0 || aliasHints.Count > 0 || requiredGroups.Count > 0))
        {
            var declares = new List<string>();
            if (requiredArguments.Count > 0) declares.Add("Required");
            if (requiredGroups.Count > 0) declares.Add("RequiredGroups");
            if (aliasHints.Count > 0) declares.Add("AliasHints");
            Disagree(spc, where,
                $"this attribute declares {List(declares)}, but it carries no Description, so this tool's "
                + $"catalogue entry is the hand-written one in {register} and that is where those facts are already "
                + "stated — as Req(...) versus Opt(...), and as each argument's second constructor argument. "
                + "Nothing here reaches tools/list, so the declaration would sit beside a register that disagrees "
                + "with it and neither reader would know which was meant. Migrate the whole entry, or state it "
                + "only in the register");
            return null;
        }

        if (described.Length > 0)
        {
            foreach (var duplicated in boundNames.GroupBy(x => x.Argument, System.StringComparer.Ordinal)
                         .Where(g => g.Count() > 1).OrderBy(g => g.Key, System.StringComparer.Ordinal))
            {
                Disagree(spc, where,
                    $"two parameters both bind the MCP argument '{duplicated.Key}' ({List(duplicated.Select(x => x.Slot))}). "
                    + "The generated catalogue entry would name it twice, and a caller sending it once would be "
                    + "read into both slots — give each parameter its own argument name, or alias them apart");
                return null;
            }

            var spellings = boundNames.GroupBy(x => x.Slot, System.StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Argument).ToList(), System.StringComparer.Ordinal);

            entries.Add(Gen.New(null,
                Cs.Literal(tool),
                Cs.Literal(described),
                Gen.ArrayOf(Gen.TypeOf(B.McpToolArgumentSpec), boundNames.Select(x =>
                {
                    var arguments = new List<CsExpression>
                    {
                        Cs.Literal(x.Argument),
                        Cs.Literal(x.Catalogue),
                        Cs.Literal(x.Required),
                        x.Hint is { Length: > 0 } h ? Cs.Literal(h) : Cs.Literal(null),
                        Cs.Literal(x.BareString),
                        OtherSpellings(spellings[x.Slot], x.Argument),
                    };
                    if (groupAnchors.Contains(x.Argument)) arguments.Add(Gen.Argument("GroupRequired", Cs.Literal(true)));
                    if (x.Schema is { } node)
                        arguments.Add(Gen.Argument("Schema", Cs.Literal(
                            node + (x.Hint is { Length: > 0 } hint ? ",\"description\":" + Literal(hint) : ""))));
                    if (x.ArrayValues) arguments.Add(Gen.Argument(ArrayValuesArgument, Cs.Literal(true)));
                    if (x.ObjectValues) arguments.Add(Gen.Argument(ObjectValuesArgument, Cs.Literal(true)));
                    return Gen.New(null, arguments.ToArray());
                }).ToArray())));
        }
        else if (Disagrees(spc, where, register, tool, declaredArgs!, boundNames, malformed)) return null;

        var controller = action.ContainingType;
        var controllerCtor = controller.InstanceConstructors
            .Where(x => x.DeclaredAccessibility == Accessibility.Public)
            .OrderByDescending(x => x.Parameters.Length)
            .FirstOrDefault();
        if (controllerCtor is null)
        {
            Refuse(spc, where, $"{controller.ToDisplayString()} has no public constructor for the wrapper to call");
            return null;
        }
        var ctorArgs = controllerCtor.Parameters
            .Select(need => Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
                    Gen.TypeOf(need.Type.ToDisplayString()))
                .Call(Cs.Id(Scope)))
            .ToArray();

        if (stamp is not null && host.GetMembers("Stamp").Length == 0)
        {
            Refuse(spc, where, $"{host.ToDisplayString()} declares no 'Stamp' member, but StampFrom asks the wrapper to stamp");
            return null;
        }

        var message = Cs.Id("__e").Member("Message");
        var kind = Cs.Id("__e").Member("Kind");
        var verbatim = new List<string>();
        if (entryMask.Length > 0) verbatim.Add(entryMask);
        verbatim.AddRange(published);
        var passedThrough = verbatim.Count == 0
            ? maskValue
            : Gen.Conditional(Gen.Is(message, Gen.AnyOf(verbatim.Select(x => Cs.ConstantPattern(Cs.Literal(x))))),
                message, maskValue);
        var publishedEnvelope = published.Count == 0
            ? []
            : new[]
            {
                Gen.Conditional(Gen.Is(message, Gen.AnyOf(published.Select(x => Cs.ConstantPattern(Cs.Literal(x))))),
                    Wire.Member("BuildToolErrorEnvelope").Call(kind, message), Cs.Literal(null)),
            };
        var maskExpr = ToolError([passedThrough, .. publishedEnvelope]);

        foreach (var reader in built)
            if (!readers.ContainsKey(reader.Key))
                readers[reader.Key] = reader.Value;

        var outcome = Cs.Id("__outcome");
        var security = new SecurityInputs(
            new Reporter(spc, where, action.Locations.FirstOrDefault()), c, ActionSecurity.Of(action, declarations),
            new ToolArguments(slots, tenantUses, scopeUses), pat.ToDisplayString(), declarations, declaredPlan);
        if (SecurityGates(security) is not { } gates) return null;
        var body = new List<CsStatement>(gates.Authentication);
        if (B.ActorEnter.Length > 0)
            body.Add(new CsStatement(StatementKind.UsingDeclaration)
            {
                Resource = Cs.Var("__actor", Cs.RawExpression(B.ActorEnter).Call(Cs.Id("__uid"))),
            });
        body.AddRange(bindings.SelectMany(x => x));
        body.AddRange(scopeEntries);
        body.AddRange(gates.Access);
        body.AddRange(gates.Admission);
        body.AddRange(gates.Permission);
        body.AddRange(bodyChecks);
        body.Add(Cs.Var("__outcome", Cs.Await(
            Gen.New(Gen.TypeOf(controller.ToDisplayString()), ctorArgs).Member(action.Name).Call(callArgs.ToArray()))));
        if (denying.Length > 0)
            body.Add(Guard(
                Gen.Is(outcome.Member("Error"), Gen.Properties(Gen.Property("Kind", Cs.ConstantPattern(ErrorKind("Forbidden"))))),
                Cs.Statement(Cs.Await(Cs.Id("AuditDenial").Call(
                    Cs.Id("__pat"), Cs.Id("__uid"), Cs.Id(denialTenantExpr), Cs.Literal(denialEntity),
                    Cs.Literal(denialOperation), denialFacts)))));
        body.Add(Guard(
            Gen.Is(outcome.Member("Error"), Gen.Capture("__e")),
            Cs.Return(Gen.Conditional(
                Gen.Is(kind, Cs.OrPattern(Cs.ConstantPattern(ErrorKind("NotFound")), Cs.ConstantPattern(ErrorKind("Forbidden")))),
                maskExpr,
                ToolError(message, Envelope(kind, message))))));
        body.Add(Guard(Gen.IsNot(outcome.Member("Value"), Gen.Capture("__v")), Cs.Return(ToolError(maskValue))));
        if (stamp is not null)
            body.Add(Cs.Statement(Cs.Id("Stamp").Call(stamp.Member(B.TenantStampMember), stamp.Member(B.ScopeStampMember))));
        if (writeAudit is not null)
            body.Add(writeAudit);
        else if (auditing.Length > 0)
            body.Add(Cs.Statement(Cs.Await(Cs.Id("Audit").Call(
                Cs.Id("__pat"), stamp!.Member(B.TenantStampMember), stamp.Member(B.ScopeStampMember), Cs.Literal(auditEntity),
                stamp.Member("Id"), Cs.Literal(auditAction)))));
        body.Add(Cs.Return(Wire.Member("ToolText").Call(new[] { Cs.Id("__id") }.Concat(resultArgs).ToArray())));

        foreach (var note in notes) spc.ReportDiagnostic(note);
        return new Gen.Tool(tool, MethodName(tool), body);
    }

    private readonly record struct MemberHint(string? Hint);

    private const string MapArgumentType = "object";
    private const string MapArgumentHelper = "TryScalarMap";
    private const string ConfiguredValuesHelper = "TryConfiguredMap";
    private const string ArrayValuesArgument = "AllowsStringArrayValues";
    private const string ObjectValuesArgument = "AllowsObjectValues";

    private static Binder? MapArgument(
        SourceProductionContext spc, string where, string parameter, INamedTypeSymbol shape,
        ConfiguredMapContainer.Verdict shaped, string prose)
    {
        var member = shaped.Property;
        var at = $"parameter '{parameter}', on member '{member.Name}' of the body shape {shape.ToDisplayString()}";

        if (!ConfiguredMapContainer.Alone(shaped, at, out var rival))
        {
            Refuse(spc, where, rival);
            return null;
        }

        if (!ConfiguredMapContainer.Declarable(shaped, at, out var undeclarable))
        {
            Refuse(spc, where, undeclarable);
            return null;
        }

        if (!McpEnvelopeSchema.Unwrap(member.Type).Nullable)
        {
            Refuse(spc, where,
                $"the marked container for {at} is {member.Type.ToDisplayString()}, which is not nullable. A "
                + "caller that configures nothing on this call sends the argument as JSON null or omits it "
                + "altogether, and both of those bind to null here — so a non-nullable member would be handed "
                + "the null it declares it cannot hold. Publishing the argument REQUIRED instead is the other "
                + "wrong answer: it would force every caller of this tool to send a map, and the map is the "
                + "channel for values whose keys are configured at run time, so a caller whose configuration has none has "
                + "nothing to put in it. Declare the member nullable");
            return null;
        }

        if (ApiParams.Read(member) is not null)
        {
            Refuse(spc, where,
                $"the marked container for {at} also carries [ApiParam]. An argument's [ApiParam] description "
                + "IS its published description, and the marker publishes this container's whole schema node "
                + "with a description already in it — so the two are two sentences for one node and one would "
                + "silently win. The marker's sentence is the one that says the keys are configured at run time, "
                + "which is the half a caller cannot work out from the shape. "
                + "Keep the marker, or drop it and describe the member by hand");
            return null;
        }

        var opted = shaped.ArrayValuesAllowed;
        var objects = shaped.ObjectValuesAllowed;
        return new Binder(
            opted || objects ? ConfiguredValuesHelper : MapArgumentHelper, MapArgumentType, Guard: true, Optional: true,
            Extra: objects ? [Cs.Literal(opted), Cs.Literal(true)] : opted ? [Cs.Literal(true)] : null,
            Schema: ConfiguredMapContainer.Node(shaped, false, prose),
            ArrayValues: opted,
            ObjectValues: objects);
    }

    private static MemberHint? MemberProse(
        SourceProductionContext spc, string where, string parameter, INamedTypeSymbol shape, IPropertySymbol member)
    {
        if (ApiParams.Read(member) is not { } prose) return new MemberHint(null);
        var at = $"parameter '{parameter}', on member '{member.Name}' of the body shape {shape.ToDisplayString()}";

        if (prose.DescriptionError is { } unrenderable)
        {
            Refuse(spc, where,
                $"the [ApiParam] description declared for {at} cannot be rendered: {unrenderable}. A body is bound "
                + "member by member, and that member's description IS the published hint for the argument a caller "
                + "sends — a placeholder left unresolved would reach the caller as its own braces in tools/list");
            return null;
        }

        if (prose.HasConstraint)
        {
            Refuse(spc, where,
                $"the [ApiParam] declared for {at} carries a CONSTRAINT (Values, ValuesFrom, MinLength, MaxLength, "
                + "Minimum, Maximum, Format or Single), and nothing anywhere would enforce it. An MCP argument is "
                + "published as a name, a JSON type and a DESCRIPTION and nothing else, so there is no keyword in "
                + "the inputSchema for a bound or a vocabulary to land in; and the generated REST endpoint reads a "
                + "body through the JSON serializer, so no check is emitted for a DTO member either. The "
                + "declaration would promise a caller that their value is verified when it is not. Describe the "
                + "member, and let the action's own reader refuse the values it knows about");
            return null;
        }

        if (prose.Description.Trim().Length == 0)
        {
            Refuse(spc, where,
                $"the [ApiParam] declared for {at} says NOTHING — no description, and nothing it constrains. On a "
                + "body member the description is the only thing this attribute can publish, so an empty one is a "
                + "no-op wearing the shape of a guarantee: the argument reaches tools/list exactly as it would "
                + "with no attribute at all. Write the description, or remove the attribute");
            return null;
        }

        return new MemberHint(prose.Description);
    }

    private bool Disagrees(
        SourceProductionContext spc, string where, string register, string tool,
        Dictionary<string, Declared> declaredArgs, List<Bound> boundNames, Dictionary<string, string> malformed)
    {
        var disagreed = false;
        foreach (var (slot, argument, expected, _, _, _, _, _, _, _) in boundNames)
            if (!declaredArgs.TryGetValue(argument, out var declaration))
            {
                Disagree(spc, where,
                    $"the wrapper binds argument '{argument}' for parameter '{slot}', which the MCP argument "
                    + $"catalogue ({register}) does not declare for tool '{tool}'. The catalogue is the register "
                    + $"clients are shown and the register McpArgumentValidation enforces: a caller sending "
                    + $"'{argument}' is refused as an unknown argument BEFORE dispatch, so this binding can never "
                    + $"receive a value. Declared for '{tool}': {List(declaredArgs.Keys)}");
                disagreed = true;
            }
            else if (declaration.Type != expected)
            {
                Disagree(spc, where,
                    $"the wrapper binds argument '{argument}' for parameter '{slot}' as a {expected}, but the MCP "
                    + $"argument catalogue ({register}) declares it '{declaration.Type}' for tool '{tool}'. "
                    + "McpArgumentValidation.ValidateKinds refuses the JSON shape the catalogue does NOT name, so "
                    + "every value a caller is allowed to send would be rejected before dispatch, or read as "
                    + "something it is not");
                disagreed = true;
            }

        foreach (var (slot, argument, _, _, _, _, guard, _, _, _) in boundNames)
            if (malformed.ContainsKey(slot) && !guard
                && declaredArgs.TryGetValue(argument, out var optional) && !optional.Required)
            {
                Disagree(spc, where,
                    $"the wrapper answers a malformed '{argument}' for parameter '{slot}' with its own literal, but "
                    + $"the MCP argument catalogue ({register}) declares '{argument}' OPTIONAL for tool '{tool}'. The "
                    + "binding that literal guards fails on an ABSENT value exactly as it does on an unreadable one, "
                    + "so a caller who sent nothing would be told what they sent was malformed. Declaring the "
                    + "argument REQUIRED is what makes the literal defensible, and now for two reasons: the "
                    + "catalogue publishes it as required in tools/list, so absence is a contract violation the "
                    + $"caller was told about, and {ValidationType}.ValidateRequired refuses that absence before "
                    + "dispatch, so the binding this literal guards can only ever fail on a value that really was "
                    + "sent and really could not be read. Declare it required, or let this slot take the Mask");
                disagreed = true;
            }

        var bound = new HashSet<string>(boundNames.Select(x => x.Argument), System.StringComparer.Ordinal);
        foreach (var required in declaredArgs.Where(x => x.Value.Required).Select(x => x.Key)
                     .OrderBy(x => x, System.StringComparer.Ordinal))
            if (!bound.Contains(required))
            {
                Disagree(spc, where,
                    $"the MCP argument catalogue ({register}) declares '{required}' REQUIRED for tool '{tool}', but "
                    + "the wrapper binds no parameter from it. Every caller has to send it and the wrapper would "
                    + $"drop it without a word. The wrapper binds: {List(bound)}");
                disagreed = true;
            }

        if (!disagreed)
        {
            var dropped = declaredArgs.Keys.Where(x => !bound.Contains(x))
                .OrderBy(x => x, System.StringComparer.Ordinal).ToList();
            if (dropped.Count > 0)
            {
                Disagree(spc, where,
                    $"the MCP argument catalogue ({register}) declares {List(dropped)} for tool '{tool}', which this "
                    + "wrapper binds nothing from. An UNDECLARED argument is refused before dispatch, but a DECLARED "
                    + "one the wrapper never reads is accepted and then silently dropped — the caller is told the "
                    + "value was taken and it never reaches the action. Bind it, or remove it from the catalogue");
                disagreed = true;
            }
        }
        return disagreed;
    }

    private static CsExpression OtherSpellings(List<string> spellings, string self)
    {
        var others = spellings.Where(x => !string.Equals(x, self, System.StringComparison.Ordinal)).ToList();
        return others.Count == 0
            ? Cs.Literal(null)
            : Gen.ArrayOf(Cs.Type<string>(), others.Select(x => Cs.Literal(x)).ToArray());
    }

    private const string EchoHelper = "Echo";

    private readonly record struct MaskPart(string Text, ImmutableArray<string> Echo);

    private bool Echoes(string literal) =>
        MaskParts(literal, out _) is { } parts && parts.Any(x => !x.Echo.IsDefault);

    private List<MaskPart>? MaskParts(string literal, out string error)
    {
        error = "";
        var parts = new List<MaskPart>();
        var start = 0;
        for (var i = 0; i < literal.Length; i++)
        {
            if (literal[i] != '{') continue;

            var close = literal.IndexOf('}', i + 1);
            if (close < 0)
            {
                error = $"the '{{' at index {i} is never closed";
                return null;
            }

            var named = literal.Substring(i + 1, close - i - 1)
                .Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToImmutableArray();
            if (named.Length == 0)
            {
                error = $"the placeholder at index {i} names no argument";
                return null;
            }
            if (named.GroupBy(x => x, System.StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1)
                is { } repeated)
            {
                error = $"the placeholder at index {i} names '{repeated.Key}' twice, and the second spelling can "
                    + "never be read";
                return null;
            }

            if (i > start) parts.Add(new MaskPart(literal.Substring(start, i - start), default));
            parts.Add(new MaskPart("", named));
            i = close;
            start = close + 1;
        }
        if (literal.Length > start) parts.Add(new MaskPart(literal.Substring(start), default));
        return parts;
    }


    private HashSet<string>? MaskedRefusals(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, IMethodSymbol action)
    {
        if ((action.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() as MethodDeclarationSyntax)
            is not { } declared || !c.ContainsSyntaxTree(declared.SyntaxTree))
            return null;

        var returned = new List<ExpressionSyntax>();
        if (declared.ExpressionBody?.Expression is { } only) returned.Add(only);
        foreach (var statement in declared.DescendantNodes().OfType<ReturnStatementSyntax>())
        {
            if (Nested(statement, declared)) continue;
            returned.Add(statement.Expression!);
        }

        var reachable = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var answer in returned)
            if (!Refusals(c, models, answer, reachable, 0))
                return null;
        return reachable;
    }

    private static bool Nested(SyntaxNode node, SyntaxNode root)
    {
        for (var walk = node.Parent; walk != root; walk = walk!.Parent)
            if (walk is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
                return true;
        return false;
    }

    private bool Refusals(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, ExpressionSyntax e,
        HashSet<string> into, int depth)
    {
        if (depth > 4) return false;
        switch (e)
        {
            case ParenthesizedExpressionSyntax parens:
                return Refusals(c, models, parens.Expression, into, depth);
            case AwaitExpressionSyntax awaited:
                return Refusals(c, models, awaited.Expression, into, depth);
            case ConditionalExpressionSyntax choice:
                return Refusals(c, models, choice.WhenTrue, into, depth + 1)
                    && Refusals(c, models, choice.WhenFalse, into, depth + 1);
            case InvocationExpressionSyntax call when c.ContainsSyntaxTree(call.SyntaxTree):
            {
                if (Model(c, models, call.SyntaxTree).GetSymbolInfo(call).Symbol is not IMethodSymbol factory
                    || factory.ContainingType.ConstructedFrom.ToDisplayString() != OutcomeType)
                    return false;
                if (factory.Name is not ("NotFound" or "Forbidden"))
                    return factory.Name is not "Fail";
                if (call.ArgumentList.Arguments.Count != 1) return false;
                if (Strings(c, models, call.ArgumentList.Arguments[0].Expression, 0) is not { } literals)
                    return false;
                foreach (var literal in literals) into.Add(literal);
                return true;
            }
            default:
                return false;
        }
    }

    private static List<string>? Strings(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, ExpressionSyntax e, int depth)
    {
        if (depth > 4) return null;
        switch (e)
        {
            case ParenthesizedExpressionSyntax parens:
                return Strings(c, models, parens.Expression, depth);
            case AwaitExpressionSyntax awaited:
                return Strings(c, models, awaited.Expression, depth);
            case ConditionalExpressionSyntax choice:
            {
                if (Strings(c, models, choice.WhenTrue, depth + 1) is not { } whenTrue) return null;
                if (Strings(c, models, choice.WhenFalse, depth + 1) is not { } whenFalse) return null;
                whenTrue.AddRange(whenFalse);
                return whenTrue;
            }
            case InvocationExpressionSyntax call when c.ContainsSyntaxTree(call.SyntaxTree):
            {
                if (Model(c, models, call.SyntaxTree).GetSymbolInfo(call).Symbol is not IMethodSymbol target
                    || target.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()
                        is not MethodDeclarationSyntax { ExpressionBody.Expression: var forwarded }
                    || !c.ContainsSyntaxTree(forwarded.SyntaxTree))
                    return null;
                return Strings(c, models, forwarded, depth + 1);
            }
            default:
                return Constant(c, models, e) is string value ? [value] : null;
        }
    }

    // The value a typed Structured method returns, without its nullable annotation: a class or record. Null for string,
    // which is JSON the method wrote itself, and for anything the codec path cannot carry as a structuredContent object.
    internal static ITypeSymbol? TypedStructured(ITypeSymbol returned) =>
        returned.SpecialType != SpecialType.System_String
        && returned.IsReferenceType
        && returned.TypeKind is Microsoft.CodeAnalysis.TypeKind.Class
            ? returned.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
            : null;

    private static IMethodSymbol? Match(Compilation c, INamedTypeSymbol view, string name, ITypeSymbol[] shape) =>
        view.GetMembers(name).OfType<IMethodSymbol>().FirstOrDefault(m =>
            m.IsStatic && m.Parameters.Length == shape.Length
            && m.Parameters.Select((p, i) => c.ClassifyCommonConversion(shape[i], p.Type).IsImplicit).All(x => x));

    internal static bool Carries(IParameterSymbol p, string attribute) =>
        p.GetAttributes().Any(x => x.ClassName() == attribute);

    private ITypeSymbol? ClearableArgument(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeArguments.Length: 1 } clearable
        && clearable.OriginalDefinition.ToDisplayString() == ClearableType
            ? clearable.TypeArguments[0]
            : null;

    private ITypeSymbol? StrictNumericArgument(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeArguments.Length: 1 } numeric
        && numeric.OriginalDefinition.ToDisplayString() == StrictNumericType
            ? numeric.TypeArguments[0]
            : null;

    internal string? ClearableRefusal(ITypeSymbol type)
    {
        if (StrictNumericArgument(type) is { } numeric
            && numeric.SpecialType is not SpecialType.System_Int32 and not SpecialType.System_Double)
            return $"{StrictNumericType} selects strict JSON-number binding for int or double; "
                + $"{numeric.ToDisplayString()} has no strict numeric reader";

        if (ClearableArgument(type) is { } element)
            return $"{ClearableType} is how an argument keeps its three answers apart — absent means UNCHANGED, "
                + "\"\" means CLEAR, and a value means SET — and only Guid and int have a reading that can tell "
                + $"those three apart. {element.ToDisplayString()} has none, so every call would bind to UNCHANGED "
                + "and a caller asking to clear the field would be told it was done";

        if (NullableValue(type) is { } nullable && ClearableArgument(nullable.TypeArguments[0]) is not null)
            return $"{nullable.TypeArguments[0].ToDisplayString()} already carries absence as its own UNCHANGED "
                + "state, so the '?' adds a FOURTH state no caller can send and no binder can produce. Drop the '?'";

        return null;
    }

    private static ITypeSymbol? SetElement(ITypeSymbol type) =>
        type is INamedTypeSymbol set
        && set.TypeArguments.Length == 1
        && (set.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IReadOnlyList<T>"
            || set.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>")
            ? set.TypeArguments[0]
            : null;

    internal static string? SetRefusal(ITypeSymbol type)
    {
        if (SetElement(Unwrapped(type)) is not { } element) return null;

        const string vocabulary =
            "a set argument's ELEMENT is read as a string or Guid, or MEMBER BY MEMBER as a positional record — "
            + "the same three readings a lone argument has, one level further in. ";

        if (element is INamedTypeSymbol { TypeKind: Microsoft.CodeAnalysis.TypeKind.Class or Microsoft.CodeAnalysis.TypeKind.Struct })
            return vocabulary
                + $"{element.ToDisplayString()} is a type with no public constructor whose parameters name its "
                + "own properties, so there is no declared member list to walk: which members exist, which are "
                + "required, and what an absent one holds would all have to be guessed, and guessing them is "
                + "DESERIALIZING an element rather than BINDING it. Give it a positional constructor, or keep "
                + "the tool hand-written";

        return vocabulary
            + $"{element.ToDisplayString()} is none of those, and reading one would not be BINDING an argument "
            + "but DESERIALIZING it: what its JSON form is, and whether a value this server cannot read is "
            + "skipped or refused, are the tool's own decisions and this declaration states none of them";
    }

    private static INamedTypeSymbol? NullableValue(ITypeSymbol type) =>
        type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? named : null;

    private static ITypeSymbol Unwrapped(ITypeSymbol type) =>
        NullableValue(type) is { } nullable ? nullable.TypeArguments[0] : type;

    internal static INamedTypeSymbol? ShapeSetElement(ITypeSymbol type)
    {
        if (SetElement(Unwrapped(type)) is not INamedTypeSymbol element) return null;
        if (element.SpecialType == SpecialType.System_String) return null;
        if (element.ToDisplayString() == "System.Guid") return null;
        return Positional(element).Length > 0 ? element : null;
    }

    private static bool OptionalSlot(ITypeSymbol type) =>
        type.NullableAnnotation == NullableAnnotation.Annotated;

    private static readonly Dictionary<string, string> ScalarShape = new(System.StringComparer.Ordinal)
    {
        ["Str"] = "a string",
        ["GidN"] = "a UUID string",
        ["IntN"] = "a whole number",
        ["DblN"] = "a number",
        ["BoolN"] = "a boolean, unquoted true or false",
    };

    private static string ReaderName(INamedTypeSymbol shape) =>
        "__McpShape_" + new string(shape.ToDisplayString().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());

    private CsStatement Unreadable(string local, string bound, string argument, string expected) =>
        Guard(Gen.IsNot(Cs.Id(local), Gen.Capture(bound)),
            Gen.Assign("__err", Args.Member("ShapeMemberUnreadable")
                .Call(Cs.Id("__path"), Cs.Literal(argument), Cs.Literal(expected))),
            Cs.Return(Cs.Literal(false)));

    private string? ShapeReader(
        SourceProductionContext spc, string where, string slot, INamedTypeSymbol shape,
        Dictionary<string, Gen.Reader> built, List<string> walking)
    {
        var method = ReaderName(shape);
        if (built.ContainsKey(method) || walking.Contains(method, System.StringComparer.Ordinal)) return method;
        walking.Add(method);

        var bindings = new List<CsStatement>();
        var parts = new List<string>();
        var index = 0;
        foreach (var member in Positional(shape))
        {
            var argument = Casing.Camel(member.Name);
            var local = $"__m{index}";
            var bound = $"__b{index}";
            var at = $"{slot}.{member.Name}";

            if (ShapeSetElement(member.Type) is { } nested)
            {
                if (ShapeReader(spc, where, at, nested, built, walking) is not { } child) return null;
                bindings.Add(Guard(
                    Gen.Not(Gen.Generic(Args.Member("TryShapeSetAt"), Gen.TypeOf(nested.ToDisplayString())).Call(
                        Cs.Id("__el"), Cs.Literal(argument),
                        Cs.Binary(CsOperator.Add, Cs.Id("__path"), Cs.Literal("." + argument)),
                        Cs.Id(child), Gen.OutVar(local), Gen.Out(Cs.Id("__err")))),
                    Cs.Return(Cs.Literal(false))));
                if (OptionalSlot(member.Type)) parts.Add(local);
                else
                {
                    bindings.Add(Unreadable(local, bound, argument, "an array of objects"));
                    parts.Add(bound);
                }
                index++;
                continue;
            }

            if (BinderFor(member.Type) is not { } binder)
            {
                Refuse(spc, where,
                    $"'{slot}' is a set whose element is the body shape {shape.ToDisplayString()}, whose member "
                    + $"'{member.Name}' is {member.Type.ToDisplayString()} — an element is bound member by member "
                    + "from the SAME argument vocabulary a scalar is, and "
                    + (ClearableRefusal(member.Type) ?? SetRefusal(member.Type) ?? "that type has no binder"));
                return null;
            }

            if (binder.Guard)
            {
                Refuse(spc, where,
                    $"'{slot}' is a set whose element is the body shape {shape.ToDisplayString()}, whose member "
                    + $"'{member.Name}' is {member.Type.ToDisplayString()} and binds through "
                    + $"{ArgsType}.{binder.Helper}. That binder words its own refusal around the ARGUMENT NAME it "
                    + "was given, and inside an element there is no argument name — there is a PATH, because the "
                    + "same member exists once per element and at every depth of the tree. A caller told that "
                    + $"'{argument}' could not be read would not learn WHICH element was wrong, which is the one "
                    + "thing the refusal is for. The readings that carry a path are the plain scalars and a "
                    + "nested set of records");
                return null;
            }

            bindings.Add(Cs.Var(local, Args.Member(binder.Helper).Call(Cs.Id("__el"), Cs.Literal(argument))));
            if (binder.Optional) parts.Add(local);
            else if (ScalarShape.TryGetValue(binder.Helper, out var expected))
            {
                bindings.Add(Unreadable(local, bound, argument, expected));
                parts.Add(bound);
            }
            else
            {
                Refuse(spc, where,
                    $"'{slot}' is a set whose element is the body shape {shape.ToDisplayString()}, whose member "
                    + $"'{member.Name}' binds through {ArgsType}.{binder.Helper} and is REQUIRED, and no wording "
                    + "is declared here for what a caller who sent an unreadable one should be told. A required "
                    + "member's refusal names the path and what the value has to be, and that second half is a "
                    + "fact about the binder that has to be stated rather than derived");
                return null;
            }
            index++;
        }

        built[method] = new Gen.Reader(method, shape.ToDisplayString(), bindings, parts.Select(Cs.Id).ToList());
        return method;
    }

    private static bool IsOptionalGuid(ITypeSymbol type) =>
        NullableValue(type) is { } nullable && nullable.TypeArguments[0].ToDisplayString() == "System.Guid";

    internal bool BindsOneArgument(ITypeSymbol type) =>
        BinderFor(type) is not null || ShapeSetElement(type) is not null;

    private static readonly string[] KindFaithfulBinders = ["Str", "BoolN", "ValueN"];

    private static bool Unfailable(Binder binder) =>
        System.Array.IndexOf(KindFaithfulBinders, binder.Helper) >= 0;

    private Binder? BinderFor(ITypeSymbol type)
    {
        if (StrictNumericArgument(type) is { } numeric)
            return numeric.SpecialType == SpecialType.System_Int32
                ? new Binder(
                    "TryStrictNumericInteger", "integer", true, true, BareString: true,
                    Schema: "\"oneOf\":[{\"type\":\"integer\"},{\"type\":\"string\",\"enum\":[\"\"]}]")
                : numeric.SpecialType == SpecialType.System_Double
                    ? new Binder(
                        "TryStrictNumericDouble", "number", true, true, BareString: true,
                        Schema: "\"oneOf\":[{\"type\":\"number\"},{\"type\":\"string\",\"enum\":[\"\"]}]")
                    : (Binder?)null;

        if (ClearableArgument(type) is { } clearable)
            return clearable.SpecialType == SpecialType.System_Int32
                ? new Binder("TryClearableInteger", "integer", true, true)
                : clearable.ToDisplayString() == "System.Guid"
                    ? new Binder("TryClearableGuid", "string", true, true)
                    : (Binder?)null;

        var optional = false;
        var target = type;
        if (NullableValue(target) is { } nullable)
        {
            target = nullable.TypeArguments[0];
            optional = true;
        }
        else if (target.IsReferenceType && target.NullableAnnotation == NullableAnnotation.Annotated)
            optional = true;

        if (target.OriginalDefinition.ToDisplayString() == JsonLiteValueType)
            return new Binder("ValueN", "any", false, optional);

        if (SetElement(target) is { } element)
            return element.SpecialType == SpecialType.System_String
                ? new Binder("TryStrSet", "array", true, true, BareString: true)
                : element.ToDisplayString() == "System.Guid"
                    ? new Binder("TryGuidSetIgnoringUnreadable", "array", true, true)
                    : (Binder?)null;

        return target.OriginalDefinition.ToDisplayString() switch
        {
            "System.Guid" => new Binder("GidN", "string", false, optional),
            "string" => new Binder("Str", "string", false, optional),
            "int" => new Binder("IntN", "integer", false, optional),
            "double" => new Binder("DblN", "number", false, optional),
            "bool" => new Binder("BoolN", "boolean", false, optional),
            "System.DateTime" when optional => new Binder("TryDate", "string", true, true),
            _ => (Binder?)null,
        };
    }


    private static Dictionary<string, Dictionary<string, Declared>>? ReadCatalogue(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, INamedTypeSymbol host, out string? error)
    {
        error = null;

        var fields = host.GetMembers(CatalogueField).OfType<IFieldSymbol>().ToList();
        if (fields.Count == 0) return new Dictionary<string, Dictionary<string, Declared>>(System.StringComparer.Ordinal);
        // A program that declares the field twice does not compile (CS0102), but the generator is run on it all the
        // same and says what is wrong rather than reading the first of the two.
        if (fields.Count != 1)
        {
            error = $"the host declares {fields.Count} field(s) named '{CatalogueField}' where exactly one is "
                + "required. That field IS the hand-written half of the MCP argument catalogue, and a wrapper's "
                + "bindings are checked against it, so it cannot be read while it is duplicated. Declaring NO such "
                + "field is a different and legal state — it says every tool's entry is generated from its own "
                + "[McpTool] Description, and a tool that carries none is then refused by name as declared NOWHERE";
            return null;
        }
        // The host is a class declared in source, so the field it holds has a declaration (a field-like event's
        // backing field is no member of the host at all: GetMembers answers the event alone).
        if (fields[0].DeclaringSyntaxReferences[0].GetSyntax()
            is not VariableDeclaratorSyntax { Initializer.Value: var listed })
        {
            error = $"the '{CatalogueField}' field has no initializer readable in source, so the argument catalogue "
                + "cannot be read here";
            return null;
        }
        if (Listed(listed) is not { } entries)
        {
            error = $"the '{CatalogueField}' initializer is not a readable collection: {Snip(listed)}";
            return null;
        }

        var catalogue = new Dictionary<string, Dictionary<string, Declared>>(System.StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry is not TupleExpressionSyntax { Arguments.Count: 3 } tuple)
            {
                error = $"a '{CatalogueField}' entry is not a 3-tuple of (name, description, arguments): {Snip(entry)}";
                return null;
            }
            if (Constant(c, models, tuple.Arguments[0].Expression) is not string tool)
            {
                error = $"a '{CatalogueField}' entry has a tool name that is not a compile-time string: "
                    + Snip(tuple.Arguments[0].Expression);
                return null;
            }
            if (catalogue.ContainsKey(tool))
            {
                error = $"'{CatalogueField}' declares tool '{tool}' twice";
                return null;
            }
            if (Listed(tuple.Arguments[2].Expression) is not { } args)
            {
                error = $"tool '{tool}' has an argument list this generator cannot read: {Snip(tuple.Arguments[2].Expression)}";
                return null;
            }

            var declared = new Dictionary<string, Declared>(System.StringComparer.Ordinal);
            foreach (var arg in args)
            {
                if (ReadArg(c, models, arg) is not { } read)
                {
                    error = $"tool '{tool}' declares an argument this generator cannot read as a (name, type, "
                        + $"required) triple: {Snip(arg)}";
                    return null;
                }
                declared[read.Name] = new Declared(read.Type, read.Required);
            }
            catalogue[tool] = declared;
        }

        if (catalogue.Count == 0)
        {
            error = $"the '{CatalogueField}' initializer is EMPTY. A register with no entries is a half-removed "
                + "one: it still reads as the place a hand-written entry belongs while declaring none. Remove the "
                + "field itself, which says every tool's entry is generated";
            return null;
        }
        return catalogue;
    }

    private static (string Name, string Type, bool Required)? ReadArg(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, ExpressionSyntax arg)
    {
        switch (arg)
        {
            case InvocationExpressionSyntax call:
            {
                if (Model(c, models, call.SyntaxTree).GetSymbolInfo(call).Symbol is not IMethodSymbol factory) return null;
                if ((factory.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() as MethodDeclarationSyntax)
                    ?.ExpressionBody?.Expression is not BaseObjectCreationExpressionSyntax made)
                    return null;
                if (Bind(c, models, made) is not { } body) return null;
                if (Constant(c, models, Slot(body, "Required")) is not bool required) return null;
                if (Constant(c, models, Slot(body, "Type")) is not string type) return null;
                if (Slot(body, "Name") is not IdentifierNameSyntax forwarded) return null;
                if (!factory.Parameters.Any(p => p.Name == forwarded.Identifier.Text)) return null;
                if (Bind(call.ArgumentList, factory) is not { } supplied) return null;
                if (Constant(c, models, Slot(supplied, forwarded.Identifier.Text)) is not string name) return null;
                return (name, type, required);
            }
            case BaseObjectCreationExpressionSyntax made:
            {
                if (Bind(c, models, made) is not { } bound) return null;
                if (Constant(c, models, Slot(bound, "Name")) is not string name) return null;
                if (Constant(c, models, Slot(bound, "Type")) is not string type) return null;
                if (Constant(c, models, Slot(bound, "Required")) is not bool required) return null;
                return (name, type, required);
            }
            default:
                return null;
        }
    }

    private static Dictionary<string, ExpressionSyntax?>? Bind(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, BaseObjectCreationExpressionSyntax made) =>
        Model(c, models, made.SyntaxTree).GetSymbolInfo(made).Symbol is IMethodSymbol ctor
            ? Bind(made.ArgumentList, ctor)
            : null;

    private static Dictionary<string, ExpressionSyntax?>? Bind(ArgumentListSyntax? list, IMethodSymbol target)
    {
        var bound = new Dictionary<string, ExpressionSyntax?>(System.StringComparer.Ordinal);
        foreach (var p in target.Parameters) bound[p.Name] = null;

        var positional = 0;
        foreach (var a in list?.Arguments ?? default)
        {
            if (a.NameColon is { } named)
            {
                bound[named.Name.Identifier.Text] = a.Expression;
                continue;
            }
            if (positional >= target.Parameters.Length) return null;
            bound[target.Parameters[positional].Name] = a.Expression;
            positional++;
        }
        return bound;
    }

    private static ExpressionSyntax? Slot(Dictionary<string, ExpressionSyntax?> bound, string key) =>
        bound.TryGetValue(key, out var e) ? e : null;

    private static IEnumerable<ExpressionSyntax>? Listed(ExpressionSyntax e) => e switch
    {
        CollectionExpressionSyntax x when x.Elements.All(el => el is ExpressionElementSyntax) =>
            x.Elements.Cast<ExpressionElementSyntax>().Select(el => el.Expression),
        InitializerExpressionSyntax x => x.Expressions,
        ImplicitArrayCreationExpressionSyntax x => x.Initializer.Expressions,
        ArrayCreationExpressionSyntax { Initializer: { } i } => i.Expressions,
        _ => null,
    };

    private static object? Constant(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, ExpressionSyntax? e)
    {
        if (e is null) return null;
        var value = Model(c, models, e.SyntaxTree).GetConstantValue(e);
        return value.HasValue ? value.Value : null;
    }

    private static SemanticModel Model(Compilation c, Dictionary<SyntaxTree, SemanticModel> models, SyntaxTree tree)
    {
        if (!models.TryGetValue(tree, out var model))
            models[tree] = model = c.GetSemanticModel(tree);
        return model;
    }

    private static string Snip(SyntaxNode n)
    {
        var text = n.ToString().Replace('\n', ' ').Replace('\r', ' ');
        return text.Length <= 90 ? text : text.Substring(0, 90) + "...";
    }

    private static string List(IEnumerable<string> names)
    {
        var ordered = names.OrderBy(x => x, System.StringComparer.Ordinal).ToList();
        return ordered.Count == 0 ? "(nothing)" : string.Join(", ", ordered);
    }

    internal static IEnumerable<IMethodSymbol> Actions(Compilation c)
    {
        foreach (var assembly in Scanned(c))
            foreach (var action in Walk(assembly.GlobalNamespace))
                yield return action;
    }

    internal static List<IAssemblySymbol> Scanned(Compilation c)
    {
        var scanned = new List<IAssemblySymbol>();
        if (c.GetTypeByMetadataName(ToolAttribute) is not { } marker) return scanned;
        var carrier = marker.ContainingAssembly.Name;

        scanned.Add(c.Assembly);
        foreach (var referenced in c.SourceModule.ReferencedAssemblySymbols)
            if (referenced.Name != carrier
                && referenced.Modules.Any(m => m.ReferencedAssemblies.Any(r => r.Name == carrier)))
                scanned.Add(referenced);
        return scanned;
    }

    private void ProseNobodyPublishes(SourceProductionContext spc, Compilation c)
    {
        var published = new HashSet<IPropertySymbol>(SymbolEqualityComparer.Default);
        foreach (var action in Actions(c))
        {
            var attr = action.GetAttributes().First(x => x.ClassName() == ToolAttribute);
            if ((Named(attr, "Description") as string ?? "").Trim().Length == 0) continue;
            foreach (var p in action.Parameters)
                if (BinderFor(p.Type) is null && p.Type is INamedTypeSymbol shape)
                    foreach (var member in Positional(shape))
                        published.Add(member);
        }

        foreach (var declared in Scanned(c)
                     .SelectMany(a => PropertiesIn(a.GlobalNamespace))
                     .Where(x => x.GetAttributes()
                         .Any(a => a.ClassName() == ApiParams.AttributeName))
                     .Except<IPropertySymbol>(published, SymbolEqualityComparer.Default)
                     .OrderBy(x => x.ToDisplayString(), System.StringComparer.Ordinal))
            spc.ReportDiagnostic(Diagnostic.Create(
                ProseNeverPublished, null, declared.ContainingType.ToDisplayString(), declared.Name));
    }

    private static IEnumerable<IPropertySymbol> PropertiesIn(INamespaceSymbol ns)
    {
        foreach (var type in ns.GetTypeMembers())
            foreach (var p in PropertiesIn(type))
                yield return p;
        foreach (var child in ns.GetNamespaceMembers())
            foreach (var p in PropertiesIn(child))
                yield return p;
    }

    private static IEnumerable<IPropertySymbol> PropertiesIn(INamedTypeSymbol type)
    {
        foreach (var p in type.GetMembers().OfType<IPropertySymbol>()) yield return p;
        foreach (var nested in type.GetTypeMembers())
            foreach (var p in PropertiesIn(nested))
                yield return p;
    }

    private static IEnumerable<IMethodSymbol> Walk(INamespaceSymbol ns)
    {
        foreach (var type in ns.GetTypeMembers())
            foreach (var m in type.GetMembers().OfType<IMethodSymbol>())
                if (m.GetAttributes().Any(x => x.ClassName() == ToolAttribute))
                    yield return m;
        foreach (var child in ns.GetNamespaceMembers())
            foreach (var m in Walk(child))
                yield return m;
    }

    internal INamedTypeSymbol? OutcomeOk(ITypeSymbol returnType)
    {
        if (returnType is not INamedTypeSymbol { IsGenericType: true } task
            || task.TypeArguments.Length != 1
            || task.ConstructedFrom.ToDisplayString() != "System.Threading.Tasks.Task<TResult>")
            return null;
        if (task.TypeArguments[0] is not INamedTypeSymbol { IsGenericType: true } outcome
            || outcome.TypeArguments.Length != 1
            || outcome.ConstructedFrom.ToDisplayString() != OutcomeType)
            return null;
        return outcome.TypeArguments[0] as INamedTypeSymbol;
    }

    internal static ImmutableArray<IPropertySymbol> Positional(INamedTypeSymbol type)
    {
        var ctor = type.InstanceConstructors
            .Where(x => x.DeclaredAccessibility == Accessibility.Public && x.Parameters.Length > 0)
            .OrderByDescending(x => x.Parameters.Length)
            .FirstOrDefault();
        if (ctor is null) return ImmutableArray<IPropertySymbol>.Empty;

        var members = ImmutableArray.CreateBuilder<IPropertySymbol>();
        foreach (var p in ctor.Parameters)
        {
            var named = type.GetMembers().OfType<IPropertySymbol>().Where(x => !x.IsStatic).ToList();
            var match = named.FirstOrDefault(x => x.Name == p.Name)
                ?? named.FirstOrDefault(x => string.Equals(x.Name, p.Name, System.StringComparison.OrdinalIgnoreCase));
            if (match is null) return ImmutableArray<IPropertySymbol>.Empty;
            members.Add(match);
        }
        return members.ToImmutable();
    }

    internal static string MethodName(string tool)
    {
        var chars = new List<char>();
        var upper = true;
        foreach (var ch in tool)
        {
            if (!char.IsLetterOrDigit(ch)) { upper = true; continue; }
            chars.Add(upper ? char.ToUpperInvariant(ch) : ch);
            upper = false;
        }
        return new string(chars.ToArray()) + "Tool";
    }

    internal static string Literal(string value) => "\"" + string.Concat(value.Select(Escaped)) + "\"";

    private static string Escaped(char ch) => ch switch
    {
        '\\' => "\\\\",
        '"' => "\\\"",
        '\n' => "\\n",
        '\r' => "\\r",
        '\t' => "\\t",
        < ' ' => "\\u" + ((int)ch).ToString("x4"),
        _ => ch.ToString(),
    };

    private static string Keyword(Accessibility a) => a == Accessibility.Public ? "public" : "internal";

    private static string Name(IMethodSymbol m) =>
        m.GetAttributes().First(x => x.ClassName() == ToolAttribute).ConstructorArguments is { Length: > 0 } a
            ? a[0].Value as string ?? "" : "";

    private static object? Named(AttributeData a, string key)
    {
        foreach (var n in a.NamedArguments)
            if (n.Key == key)
                return n.Value.Kind == TypedConstantKind.Array ? n.Value.Values : n.Value.Value;
        return null;
    }

    private static IReadOnlyCollection<string> DeclaredDenialRows(INamedTypeSymbol host)
    {
        var declared = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var member in host.GetMembers("AuditDenial"))
            foreach (var attribute in member.GetAttributes())
                if (attribute.ClassSimpleName() == DenialRowsAttribute + "Attribute"
                    && attribute.ConstructorArguments.Length > 0)
                    foreach (var entity in attribute.ConstructorArguments[0].Values
                                 .Select(x => (x.Value as string ?? "").Trim())
                                 .Where(x => x.Length > 0))
                        declared.Add(entity);
        return declared;
    }

    private static string Quoted(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    internal static ImmutableHashSet<string> CoveredKinds(Compilation c, ApiLiteBindings b) =>
        c.GetTypeByMetadataName(b.ResolvableKinds) is not { } kinds
            ? ImmutableHashSet<string>.Empty
            : kinds.GetMembers().OfType<IFieldSymbol>()
                .Where(f => f.IsConst && f.Type.SpecialType == SpecialType.System_String && f.ConstantValue is string)
                .Select(f => (string)f.ConstantValue!)
                .ToImmutableHashSet(System.StringComparer.Ordinal);

    private static List<Tenancy>? ReadScopes(
        SourceProductionContext spc, IMethodSymbol action, string where, ImmutableHashSet<string> covered)
    {
        var declarations = action.GetAttributes().Where(x => x.ClassName() == ScopeAttribute).ToList();
        if (declarations.Count == 0)
        {
            spc.ReportDiagnostic(Diagnostic.Create(ScopeUnclassified, null, where));
            return null;
        }

        var scopes = new List<Tenancy>();
        foreach (var declared in declarations)
        {
            if (ReadScope(spc, declared, where, covered) is not { } scope) return null;
            scopes.Add(scope);
        }

        if (scopes.Count > 1 && scopes.Any(x => x.Class == TenantFreeClass))
        {
            spc.ReportDiagnostic(Diagnostic.Create(
                ScopeShape, null, where, "TenantFree stands alone: a tool that names a tenant or a scope is not tenant-free"));
            return null;
        }

        return scopes;
    }

    private static Tenancy? ReadScope(
        SourceProductionContext spc, AttributeData declared, string where, ImmutableHashSet<string> covered)
    {
        var scope = ScopeClassName(declared);
        var kind = (Named(declared, "Kind") as string ?? "").Trim();
        var idArg = (Named(declared, "IdArg") as string ?? "").Trim();
        var reason = (Named(declared, "Reason") as string ?? "").Trim();
        var tenantArg = (Named(declared, "TenantArg") as string ?? "").Trim();
        var scopeArg = (Named(declared, "ScopeArg") as string ?? "").Trim();
        var absentReason = (Named(declared, "AbsentReason") as string ?? "").Trim();

        var shape = scope switch
        {
            ResolvedClass when kind.Length == 0 || idArg.Length == 0 => "Resolved needs both Kind and IdArg",
            BoundClass or TenantFreeClass when kind.Length > 0 || idArg.Length > 0 =>
                $"{scope} carries no Kind or IdArg",
            BoundClass or ResolvedClass when reason.Length > 0 => $"{scope} carries no Reason",
            TenantFreeClass when absentReason.Length > 0 => "TenantFree carries no AbsentReason",
            BoundClass when tenantArg.Length == 0 && scopeArg.Length == 0 =>
                "Bound needs TenantArg or ScopeArg, the declared argument its tenancy comes from",
            ResolvedClass or TenantFreeClass when tenantArg.Length > 0 || scopeArg.Length > 0 =>
                $"{scope} carries no TenantArg or ScopeArg",
            BoundClass or ResolvedClass or TenantFreeClass => null,
            _ => "the class is not Bound, Resolved or TenantFree",
        };
        if (shape is not null)
        {
            spc.ReportDiagnostic(Diagnostic.Create(ScopeShape, null, where, shape));
            return null;
        }

        if (scope == TenantFreeClass && reason.Length == 0)
        {
            spc.ReportDiagnostic(Diagnostic.Create(TenancyTenantFreeNoReason, null, where));
            return null;
        }

        if (scope == ResolvedClass && !covered.Contains(kind))
        {
            spc.ReportDiagnostic(Diagnostic.Create(ScopeKindNotCovered, null, where, kind, List(covered)));
            return null;
        }

        return new Tenancy(scope, kind, idArg, reason, tenantArg, scopeArg, absentReason);
    }

    private static string ScopeClassName(AttributeData declared) =>
        declared.ConstructorArguments.Length == 1
        && declared.ConstructorArguments[0] is { Type: INamedTypeSymbol type, Value: { } value }
            ? type.GetMembers().OfType<IFieldSymbol>()
                .FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, value))?.Name ?? ""
            : "";

    private static void Refuse(SourceProductionContext spc, string where, string reason) =>
        spc.ReportDiagnostic(Diagnostic.Create(ToolNotEmittable, null, where, reason));

    private static void NoDenialRow(
        SourceProductionContext spc, string where, string tool, string entity, string host, string reason) =>
        spc.ReportDiagnostic(Diagnostic.Create(NoDenialRowShape, null, where, tool, entity, host, reason));

    private static void Disagree(SourceProductionContext spc, string where, string reason) =>
        spc.ReportDiagnostic(Diagnostic.Create(CatalogueDisagrees, null, where, reason));

    private static readonly DiagnosticDescriptor ToolNotEmittable = new(
        "APILITE007", "An [McpTool] declaration cannot be turned into an MCP wrapper",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ScopeUnclassified = new(
        "APILITE022", "An [McpTool] declares no access",
        "{0}: the tool carries no access declaration. Declare Bound, Resolved or Unscoped; an unclassified tool is refused, never defaulted.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ScopeKindNotCovered = new(
        "APILITE023", "A Resolved access declaration names a kind the resolvable kinds do not cover",
        "{0}: Resolved kind '{1}' is not in ResolvableKinds ({2}). Add the kind to the type the ApiLiteResolvableKinds binding names, or declare the tool unscoped with a Reason.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ScopeIdArgUndeclared = new(
        "APILITE024", "A Resolved access declaration names an IdArg the tool does not declare",
        "{0}: Resolved IdArg '{1}' is not a declared argument. Declared: {2}.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor TenancyTenantFreeNoReason = new(
        "APILITE025", "An unscoped access declaration declares no Reason",
        "{0}: an unscoped declaration needs a non-blank Reason stating why no model applies",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ScopeArgUndeclared = new(
        "APILITE027", "An access declaration names a model argument the tool does not declare",
        "{0}: {1} '{2}' is not a declared argument. Declared: {3}.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ScopeNotCarried = new(
        "APILITE028", "An [McpTool] publishes every model argument optional and declares no AbsentReason",
        "{0}: every model argument ({1}) is optional, so a call can carry none of them and reach the admission stage with no id. Declare each other id the action honours as its own access declaration, and state in AbsentReason what the action does when no such argument is carried.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ScopeShape = new(
        "APILITE026", "An access declaration carries the wrong members for its class",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor CatalogueDisagrees = new(
        "APILITE009", "A generated MCP wrapper and the MCP argument catalogue disagree",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ConstantStatedTwice = new(
        "APILITE013", "An envelope property states its schema constant twice, in two different values",
        "{0}",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor ProseNeverPublished = new(
        "APILITE014", "An [ApiParam] on a property reaches no published MCP argument",
        "'{0}.{1}' carries [ApiParam], and no MCP tool publishes it. A property-targeted [ApiParam] has exactly one "
        + "reader: the member-by-member binding of a BODY SHAPE, on an [McpTool] action whose Description makes the "
        + "generator emit that tool's whole catalogue entry. This property is not such a member — either no "
        + "[McpTool] action takes its declaring type as a body shape, or the tool that does still hand-declares its "
        + "entry in the MCP argument catalogue, where the hand-written hint wins and this text is read by nobody. "
        + "It would compile and publish nothing, which is the silent no-op this attribute exists on a body member "
        + "to remove. Bind the shape from a described [McpTool] action, or drop the declaration.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor NoDenialRowShape = new(
        "APILITE015", "An [McpTool] declares AuditDenial for an entity type the host has no denial-row shape for",
        "{0}: '{1}' declares AuditDenial for the entity type '{2}', and {3} cannot record one: {4}",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor ToolDeclaredTwice = new(
        "APILITE010", "Two [McpTool] declarations claim the same tool name",
        "the tool '{0}' is declared on more than one action ({1}). One MCP tool name reaches ONE composition: a " +
        "dispatcher that picked between them on which arguments happen to be present would be choosing an " +
        "authorization path from caller-supplied input, and which of the two a client reached would depend on " +
        "declaration order. A tool that really needs two disjoint argument sets stays hand-written until the " +
        "selection is expressible here.",
        "ApiLite", DiagnosticSeverity.Error, true);
}

using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RuntimeNoConceptTests
{
    public sealed class PlantedRegistry
    {
        public static readonly Dictionary<string, Type> Models = [];
    }

    public sealed class PlantedKinds
    {
        public static readonly IReadOnlyDictionary<string, Type> ReadOnly = new Dictionary<string, Type>();
        public static readonly System.Collections.Immutable.ImmutableDictionary<string, Type> Frozen =
            System.Collections.Immutable.ImmutableDictionary<string, Type>.Empty;
        public static readonly Type[] Array = [];
        public static readonly List<string> Names = [];
        public static readonly Lazy<Dictionary<string, Type>> Deferred = new(() => []);
        public static readonly Func<IEnumerable<Type>> Factory = () => [];
        public static readonly string Text = "text";
        public const string Literal = "literal";
    }

    public sealed class ModelRegistry;

    public sealed class ReadsDeclaration
    {
        public static string Run() => typeof(Neemle.ApiLite.Declarations.ApiLiteModelAttribute).Name;
    }

    public sealed class ReadsLiteral
    {
        public static string Run() => "ApiLiteGate";
    }

    public sealed class ReadsAttributes
    {
        public static object[] Run() => typeof(ReadsAttributes).Assembly.GetCustomAttributes(false);
    }

    public interface IResourceAccess;

    private static readonly Assembly Runtime = typeof(McpHost).Assembly;

    private static readonly Type[] Types = Runtime.GetTypes();

    private static readonly string[] Expected =
    [
        "ApiLiteDenialAuditAttribute", "ApiLiteFactsAttribute", "ApiLiteGateAttribute", "ApiLiteModelAttribute",
        "ApiLiteWriteAuditAttribute", "McpAccessAttribute", "McpAccessClass",
    ];

    private static readonly string[] Registry =
    [
        "Neemle.ApiLite.ApiLiteRegistry.mcpHosts", "Neemle.ApiLite.ApiLiteRegistry.modules",
        "Neemle.ApiLite.ApiLiteRegistry.protocolModules",
    ];

    private static readonly string[] ConstantTables =
    [
        "Neemle.ApiLite.AuthDescriptorText.LoopbackHosts", "Neemle.ApiLite.AuthDescriptorText.WebPrefixes",
        "Neemle.ApiLite.AuthPrincipal.NoValues", "Neemle.ApiLite.McpArgumentValidation.DeclarableTypes",
        "Neemle.ApiLite.McpArgumentValidation.ScalarKinds", "Neemle.ApiLite.McpArgumentValidation.WireKinds",
        "Neemle.ApiLite.McpHost.NoSchemas", "Neemle.ApiLite.McpHost.NoToolAccess",
        "Neemle.ApiLite.McpMarkupLeakGate.Prefixes", "Neemle.ApiLite.McpMarkupLeakGate.WrapperElements",
        "Neemle.ApiLite.McpSseAccept.Ranges", "Neemle.ApiLite.ResourceMetadata.NoValues",
    ];

    private static readonly string[] ReadsOfAttributes = [];

    private static readonly string[] Ports =
    [
        "IAdmissionStage", "IAuthenticationProvider", "IAuthenticator", "IAuthorizer", "IMcpChangeSignal",
        "IMcpEventSource", "IMcpEventTypeRegistry",
        "IMcpProgress", "IMcpSignalDistributor", "IMcpToolRegistry", "IMcpVisibilityHook", "IMcpWebhookClient", "IMcpWebhookStore",
        "IPatCredentialProvider",
        "IPatMapper`1", "McpHost",
    ];

    private static Type[] Declarations => [.. Types.Where(t => Expected.Contains(t.Name) && IsDeclaration(t))];

    private static bool IsDeclaration(Type type) =>
        type.Namespace == "Neemle.ApiLite.Declarations" || type.Name is "McpAccessAttribute" or "McpAccessClass";

    [Fact(DisplayName = "[APIL-185 AC2] the declaration types of the runtime are exactly the inert attributes of the "
        + "model, gate, facts, denial-audit, write-audit and access declarations")]
    public void The_declaration_types_are_the_allow_list()
    {
        var found = Types.Where(IsDeclaration).Select(t => t.Name).Order(StringComparer.Ordinal);

        Assert.Equal(Expected, found);
    }

    [Fact(DisplayName = "[APIL-185 AC2] each declaration attribute is sealed, holds no logic and reads nothing: its "
        + "members are accessors and one constructor, and its IL calls only the base constructor")]
    public void Each_declaration_is_inert()
    {
        foreach (var type in Declarations.Where(t => t.IsClass))
        {
            Assert.True(type.IsSealed, type.Name);
            Assert.Equal(typeof(Attribute), type.BaseType);
            Assert.Empty(type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
            Assert.All(IlScan.Bodies(type), method => Assert.True(method.IsSpecialName || method.IsConstructor));
            var references = IlScan.Bodies(type).SelectMany(IlScan.Members)
                .Where(member => member.DeclaringType != typeof(Attribute) && member.DeclaringType != type)
                .Select(member => type.Name + " -> " + member.DeclaringType!.Name + "." + member.Name);
            Assert.Empty(references);
            Assert.DoesNotContain(
                IlScan.Bodies(type).SelectMany(IlScan.Opcodes),
                code => code.Name!.StartsWith("b", StringComparison.Ordinal) || code.Name == "switch");
        }
    }

    [Fact(DisplayName = "[APIL-185 AC2] no runtime method reads, names or builds a declaration: no IL reference to a "
        + "declaration type and no string that names one")]
    public void Nothing_else_touches_a_declaration() =>
        Assert.Empty(RuntimeConceptScan.DeclarationUses(Types, Declarations.ToHashSet()));

    [Fact(DisplayName = "[APIL-185 AC2] the runtime holds no registry: every static collection or array field is one "
        + "of the three lists generated code registers its modules and MCP hosts in or a listed table of constants")]
    public void The_runtime_holds_no_registry()
    {
        string[] allowed = [.. Registry, .. ConstantTables];

        Assert.Equal(allowed.Order(StringComparer.Ordinal), RuntimeConceptScan.StaticCollections(Types));
    }

    [Fact(DisplayName = "[APIL-185 AC2] the runtime has no type named for a model, a tenant or a workspace beyond the "
        + "declaration attributes")]
    public void The_runtime_names_no_model_type() =>
        Assert.Empty(RuntimeConceptScan.ModelNames(Types, Declarations));

    [Fact(DisplayName = "[APIL-185 AC2] the public ports of the runtime are the listed ones: none asks a host about a "
        + "resource")]
    public void The_runtime_has_no_resource_port() =>
        Assert.Equal(Ports, RuntimeConceptScan.Ports(Types));

    [Fact(DisplayName = "[APIL-185 AC2] the runtime reads no attribute of any assembly at run time")]
    public void The_runtime_reads_no_attribute() =>
        Assert.Equal(ReadsOfAttributes, RuntimeConceptScan.AttributeReads(Types));

    [Fact(DisplayName = "[APIL-185 AC2] the scans see each planted concept: a registry, a model type, a declaration "
        + "read by type and by name, an attribute read, a resource port")]
    public void The_scans_catch_the_planted_concepts()
    {
        var planted = new[]
        {
            typeof(PlantedRegistry), typeof(ModelRegistry), typeof(ReadsDeclaration), typeof(ReadsLiteral),
            typeof(ReadsAttributes), typeof(IResourceAccess),
        };
        var declarations = new HashSet<Type> { typeof(Neemle.ApiLite.Declarations.ApiLiteModelAttribute) };

        var registries = RuntimeConceptScan.StaticCollections(planted);

        Assert.Equal([typeof(PlantedRegistry).FullName! + ".Models"], registries);
        Assert.Equal([typeof(ModelRegistry).FullName!], RuntimeConceptScan.ModelNames(planted, []));
        var uses = RuntimeConceptScan.DeclarationUses(planted, declarations);
        Assert.Contains(uses, u => u.Contains("ReadsDeclaration.Run"));
        Assert.Contains(uses, u => u.Contains("\"ApiLiteGate\""));
        Assert.Contains(RuntimeConceptScan.AttributeReads(planted), r => r.Contains("Assembly.GetCustomAttributes"));
        Assert.Equal(["IResourceAccess"], RuntimeConceptScan.Ports(planted));
    }

    [Fact(DisplayName = "[APIL-185 AC2] the static-collection scan sees a read-only dictionary, an immutable "
        + "dictionary, an array, a list of strings and a lazy dictionary, and passes a string, a constant, a delegate")]
    public void The_scan_sees_every_kind_of_static_holder()
    {
        var name = typeof(PlantedKinds).FullName + ".";

        Assert.Equal(
            [name + "Array", name + "Deferred", name + "Frozen", name + "Names", name + "ReadOnly"],
            RuntimeConceptScan.StaticCollections([typeof(PlantedKinds)]));
    }

    [Fact(DisplayName = "[APIL-185 AC2] the IL walk resolves every body of the runtime: tokens, strings and opcodes "
        + "of a large assembly are read without a gap")]
    public void The_il_walk_is_whole()
    {
        var bodies = Types.SelectMany(IlScan.Bodies).Where(m => m.GetMethodBody() is not null).ToArray();

        Assert.True(bodies.Length > 1000, bodies.Length.ToString());
        Assert.Contains(bodies.SelectMany(IlScan.Members), m => m.Name == "HasPermissionAsync");
        Assert.Contains(bodies.SelectMany(IlScan.Strings), s => s.Contains("Forbidden", StringComparison.Ordinal));
    }
}

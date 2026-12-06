using Neemle.ApiLite.Validation;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the attributes a controller is declared with, read back by reflection from a class
// that carries them: the constructor argument, every named property and its default, and the targets they allow.
[Trait("Layer", "Unit")]
public sealed class RuntimeAttributeSurfaceTests
{
    [ApiController("things", Versioned = true, SkipTenantResolution = true)]
    private sealed class Declared
    {
        [Get("a/{id}"), Post("b"), Put("c"), Delete("d")]
        [RequirePermission("p.read"), RequireTenantOwnerOrPermission("p.owner")]
        [AuditPermissionDenial("thing", "update", EntityIdRouteParameter = "id")]
        [McpDenialRows("thing", "other")]
        [McpTenancy(McpTenancyClass.Resolved, Kind = "k", IdArg = "i", Reason = "r", TenantArg = "t", ScopeArg = "s",
            AbsentReason = "a")]
        [McpTool("t.x", Description = "d", Mask = "m", EntryMask = "e", PublishedRefusals = ["p"], AuditDenial = "ad",
            DenialTenant = "dt", DenialFacts = ["f"], View = typeof(string), Serialized = typeof(int), Render = "R",
            Structured = "S", StampFrom = "sf", Audit = "au", Arguments = ["x"], AliasHints = ["h"], Required = ["q"],
            RequiredGroups = ["g"], Malformed = ["w"])]
        public void Act(
            [ApiParam("desc", Single = true, Values = ["v"], ValuesFrom = typeof(string), NumbersFrom = typeof(int),
                MinLength = 1, MaxLength = 2, Minimum = 3.5, Maximum = 4.5, Format = "f"), MaxLength(5), MinLength(6)]
            string p)
        {
        }

        [WireIgnore(Condition = WireIgnoreCondition.WhenWritingNull)]
        public string? Ignored { get; set; }

        [McpSchemaConst("c"), McpSchemaFragment("{\"type\":\"string\"}"), McpSchemaProse("p")]
        public string Schema { get; set; } = "";

        [McpConfiguredMap(AllowsStringArrayValues = true, AllowsObjectValues = true)]
        public ConfiguredFieldMap? Fields { get; set; }
    }

    [Fact(DisplayName = "the configured map attribute keeps its two flags and defaults them off")]
    public void The_configured_map_attribute()
    {
        var declared = One<McpConfiguredMapAttribute>(typeof(Declared).GetProperty(nameof(Declared.Fields))!);
        var plain = new McpConfiguredMapAttribute();

        Assert.True(declared.AllowsStringArrayValues);
        Assert.True(declared.AllowsObjectValues);
        Assert.False(plain.AllowsStringArrayValues);
        Assert.False(plain.AllowsObjectValues);
    }

    private static T One<T>(System.Reflection.ICustomAttributeProvider member) where T : Attribute =>
        member.GetCustomAttributes(typeof(T), false).Cast<T>().Single();

    private static readonly System.Reflection.MethodInfo Act = typeof(Declared).GetMethod(nameof(Declared.Act))!;

    [Fact(DisplayName = "the controller attribute keeps its prefix and flags, and defaults them off")]
    public void The_controller_attribute()
    {
        var declared = One<ApiControllerAttribute>(typeof(Declared));
        var plain = new ApiControllerAttribute();

        Assert.Equal("things", declared.Prefix);
        Assert.True(declared.Versioned);
        Assert.True(declared.SkipTenantResolution);
        Assert.Equal("", plain.Prefix);
        Assert.False(plain.Versioned);
        Assert.False(plain.SkipTenantResolution);
    }

    [Fact(DisplayName = "the route, permission, audit, denial and tenancy attributes read back as declared")]
    public void The_method_attributes()
    {
        var method = typeof(Declared).GetMethod(nameof(Declared.Act))!;

        var audit = One<AuditPermissionDenialAttribute>(method);
        var tenancy = One<McpTenancyAttribute>(method);

        Assert.Single(method.GetCustomAttributes(typeof(GetAttribute), false));
        Assert.Single(method.GetCustomAttributes(typeof(PostAttribute), false));
        Assert.Single(method.GetCustomAttributes(typeof(PutAttribute), false));
        Assert.Single(method.GetCustomAttributes(typeof(DeleteAttribute), false));
        Assert.Single(method.GetCustomAttributes(typeof(RequirePermissionAttribute), false));
        Assert.Single(method.GetCustomAttributes(typeof(RequireTenantOwnerOrPermissionAttribute), false));
        Assert.Equal(("thing", "update", "id"), (audit.EntityType, audit.Attempted, audit.EntityIdRouteParameter));
        Assert.Null(new AuditPermissionDenialAttribute("e", "a").EntityIdRouteParameter);
        Assert.Equal(["thing", "other"], One<McpDenialRowsAttribute>(method).EntityTypes);
        Assert.Equal(
            (McpTenancyClass.Resolved, "k", "i", "r", "t", "s", "a"),
            (tenancy.Tenancy, tenancy.Kind, tenancy.IdArg, tenancy.Reason, tenancy.TenantArg, tenancy.ScopeArg,
                tenancy.AbsentReason));
        var plain = new McpTenancyAttribute(McpTenancyClass.Bound);
        Assert.Equal(
            ("", "", "", "", "", ""),
            (plain.Kind, plain.IdArg, plain.Reason, plain.TenantArg, plain.ScopeArg, plain.AbsentReason));
    }

    [Fact(DisplayName = "the tool attribute reads back every named property and defaults them empty")]
    public void The_tool_attribute()
    {
        var tool = One<McpToolAttribute>(Act);
        var plain = new McpToolAttribute("t");

        Assert.Equal(("t.x", "d", "m", "e", "ad", "dt", "R", "S", "sf", "au"),
            (tool.Tool, tool.Description, tool.Mask, tool.EntryMask, tool.AuditDenial, tool.DenialTenant, tool.Render,
                tool.Structured, tool.StampFrom, tool.Audit));
        Assert.Equal(["p"], tool.PublishedRefusals);
        Assert.Equal(["f"], tool.DenialFacts);
        Assert.Equal((typeof(string), typeof(int)), (tool.View, tool.Serialized));
        Assert.Equal(new[] { "x", "h", "q", "g", "w" }, tool.Arguments.Concat(tool.AliasHints).Concat(tool.Required)
            .Concat(tool.RequiredGroups).Concat(tool.Malformed).ToArray());
        Assert.Equal(("t", "", "", "", "", "", "Render", "", "", ""),
            (plain.Tool, plain.Description, plain.Mask, plain.EntryMask, plain.AuditDenial, plain.DenialTenant,
                plain.Render, plain.Structured, plain.StampFrom, plain.Audit));
        Assert.Empty(plain.PublishedRefusals.Concat(plain.DenialFacts).Concat(plain.Arguments).Concat(plain.AliasHints)
            .Concat(plain.Required).Concat(plain.RequiredGroups).Concat(plain.Malformed));
        Assert.Null(plain.View);
        Assert.Null(plain.Serialized);
    }

    [Fact(DisplayName = "the parameter attribute reads back every named property and defaults them empty")]
    public void The_parameter_attribute()
    {
        var param = One<ApiParamAttribute>(Act.GetParameters()[0]);
        var plain = new ApiParamAttribute();

        Assert.Equal(("desc", true, 1, 2, 3.5, 4.5, "f"),
            (param.Description, param.Single, param.MinLength, param.MaxLength, param.Minimum, param.Maximum,
                param.Format));
        Assert.Equal(["v"], param.Values);
        Assert.Equal((typeof(string), typeof(int)), (param.ValuesFrom, param.NumbersFrom));
        Assert.Equal(("", false, 0, 0, 0d, 0d, ""),
            (plain.Description, plain.Single, plain.MinLength, plain.MaxLength, plain.Minimum, plain.Maximum,
                plain.Format));
        Assert.Empty(plain.Values);
        Assert.Null(plain.ValuesFrom);
        Assert.Null(plain.NumbersFrom);
        var parameter = Act.GetParameters()[0];
        Assert.NotNull(One<MaxLengthAttribute>(parameter));
        Assert.NotNull(One<MinLengthAttribute>(parameter));
    }

    [Fact(DisplayName = "the property attributes read back: ignore condition, constant, fragment and prose")]
    public void The_property_attributes()
    {
        var ignored = typeof(Declared).GetProperty(nameof(Declared.Ignored))!;
        var schema = typeof(Declared).GetProperty(nameof(Declared.Schema))!;

        Assert.Equal(
            WireIgnoreCondition.WhenWritingNull,
            One<WireIgnoreAttribute>(ignored).Condition);
        Assert.Equal(WireIgnoreCondition.Always, new WireIgnoreAttribute().Condition);
        Assert.Equal("c", One<McpSchemaConstAttribute>(schema).Value);
        Assert.Equal("{\"type\":\"string\"}", One<McpSchemaFragmentAttribute>(schema).Schema);
        Assert.Equal("p", One<McpSchemaProseAttribute>(schema).Description);
    }

    [Fact(DisplayName = "the assembly-level route prefix attribute is constructible")]
    public void The_route_prefix_attribute()
    {
        Assert.NotNull(new ApiRoutePrefixAttribute("/api"));
        Assert.True(typeof(ApiRoutePrefixAttribute).GetCustomAttributes(typeof(AttributeUsageAttribute), false)
            .Cast<AttributeUsageAttribute>().Single().ValidOn == AttributeTargets.Assembly);
    }
}

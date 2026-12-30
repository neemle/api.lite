namespace PackCheck;

// The sources of the peer-read arms. The peers are stand-ins that name no real library.
internal static class PeerReadSources
{
    internal const string PeerProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>netstandard2.0</TargetFramework>
            <LangVersion>latest</LangVersion>
            <Nullable>enable</Nullable>
            <IsRoslynComponent>true</IsRoslynComponent>
            <EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>
            <NuGetAudit>false</NuGetAudit>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="__ROSLYN__" PrivateAssets="all" />
          </ItemGroup>
        </Project>
        """;

    // A generator that adds the text as Peer.g.cs.
    internal static string Emitting(string text) => Generator(
        "context.RegisterSourceOutput(context.CompilationProvider, static (spc, _) => spc.AddSource(\"Peer.g.cs\", "
        + "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n") + "\"));");

    internal static string Generator(string initialize) => $$"""
        using System;
        using System.Linq;
        using Microsoft.CodeAnalysis;

        namespace StandIn;

        [Generator]
        public sealed class StandInGenerator : IIncrementalGenerator
        {
            public void Initialize(IncrementalGeneratorInitializationContext context)
            {
                {{initialize}}
            }
        }
        """;

    // Max is the text of limits.txt, the build property and the file's metadata added up.
    internal const string InputsReader = """
        var values = context.AdditionalTextsProvider.Where(static f => f.Path.EndsWith("limits.txt"))
            .Combine(context.AnalyzerConfigOptionsProvider);
        context.RegisterSourceOutput(values, static (spc, pair) =>
        {
            pair.Right.GlobalOptions.TryGetValue("build_property.PeerBase", out var property);
            pair.Right.GetOptions(pair.Left).TryGetValue("build_metadata.AdditionalFiles.Extra", out var extra);
            var max = int.Parse(pair.Left.GetText()!.ToString().Trim()) + int.Parse(property ?? "0")
                + int.Parse(extra ?? "0");
            spc.AddSource("Peer.g.cs",
                "namespace Supplied { public static class Texts { public const int N = " + max + "; } }");
        });
        """;

    internal static string Constant(int value) =>
        $"namespace Supplied {{ public static class Texts {{ public const int N = {value}; }} }}";

    internal const string LimitHost = """
        using Neemle.ApiLite;
        using Supplied;

        namespace PackConsumer.Limited;

        [ApiController("limited")]
        public sealed class Rows
        {
            [Get("find")]
            public Task<Outcome<int>> Find([ApiParam("q", MaxLength = Texts.N)] string q) =>
                throw new NotImplementedException();
        }
        """;

    // Every value of P1 to P5 and a member a peer adds.
    internal const string Values = """
        #nullable enable
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        using Supplied;

        namespace PackConsumer.Values;

        public sealed record Row(int A);

        public static class RowView
        {
            public static string Render(Row row) => "row";
        }

        public sealed record Body(
            [property: OneOf(typeof(Kind))] string Color,
            Kind Choice,
            string Fallback = Texts.A,
            int Count = Texts.N);

        public sealed record Shape(
            [property: ApiParam(Texts.A)] string Name,
            int Count = Texts.N);

        public sealed class Tagged
        {
            [Wire(Texts.A)] public string? Tag { get; set; }
        }

        public sealed partial class Grown
        {
            public string? Name { get; set; }
        }

        public enum Kind { Red = Texts.N, Blue }

        [AttributeUsage(AttributeTargets.Property)]
        public sealed class WireAttribute(string name) : Attribute
        {
            public string Name { get; } = name;
        }

        [ApiController("values")]
        public sealed class Rows
        {
            [Get("find")]
            public Task<Outcome<Row>> Find(
                [ApiParam("q", MinLength = Texts.N, Format = Texts.Format)] string q,
                [ApiParam("k", ValuesFrom = typeof(Colors))] string kind,
                [ApiParam("up to {Max}", NumbersFrom = typeof(Limits))] int take) =>
                throw new NotImplementedException();

            [Get("list")]
            public Task<Outcome<Row>> List(
                [ApiParam("n", MaxLength = Texts.N)] string name,
                [ApiParam("low", Minimum = Texts.N, Maximum = 9)] int low,
                [ApiParam("v", Values = new[] { Texts.A, "b" })] string tag,
                [ApiParam(Texts.A, Single = true)] IReadOnlyList<string> many) =>
                throw new NotImplementedException();

            [Post("add")]
            public Task<Outcome<Row>> Add(Body body) => throw new NotImplementedException();

            [Post("shape")]
            public Task<Outcome<Row>> Take(Shape shape) => throw new NotImplementedException();

            [Post("tag")]
            public Task<Outcome<Row>> Tag(Tagged body) => throw new NotImplementedException();

            [Post("grow")]
            public Task<Outcome<Row>> Grow(Grown body) => throw new NotImplementedException();
        }

        public sealed class Tools
        {
            [McpTool("values.make", Description = "d", Mask = "m", View = typeof(RowView))]
            public Task<Outcome<Row>> Make(Shape shape) => throw new NotImplementedException();
        }
        """;

    internal const string Supplied = """
        #nullable enable
        namespace Supplied
        {
            public static class Texts
            {
                public const string A = "alpha";
                public const string Format = "uuid";
                public const int N = 3;
            }

            public static class Limits
            {
                public const int Max = 7;
            }

            public enum Colors { Red, Blue }
        }

        namespace PackConsumer.Values
        {
            public sealed partial class Grown
            {
                [Neemle.ApiLite.Validation.Required] public string? Added { get; set; }
            }
        }
        """;

    // P6: a peer constant that disagrees with the schema constant of its property.
    internal const string Disagreeing = """
        using Neemle.ApiLite;
        using Supplied;

        namespace PackConsumer.Stated;

        public sealed class Envelope
        {
            [McpSchemaConst("x")] public string Kind => Texts.A;
        }

        [ApiController("stated")]
        public sealed class Rows
        {
            [Get("find")]
            public Task<Outcome<int>> Find() => throw new NotImplementedException();
        }
        """;

    // A host with the framework's generators: System.Text.Json's (under stj), Regex's, LoggerMessage's and Razor's,
    // and the request delegate generator where the project turns it on.
    internal const string Framework = """
        using System.Text.Json.Serialization;
        using System.Text.RegularExpressions;
        using Microsoft.Extensions.Logging;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace PackConsumer.Framed;

        public sealed record Row(int A);

        public sealed record Put([property: MaxLength(3)] string Tag);

        [JsonSerializable(typeof(Row))]
        [JsonSerializable(typeof(Put))]
        public partial class Context : JsonSerializerContext;

        public static partial class Texts
        {
            [GeneratedRegex("^a+$")]
            public static partial Regex As();

            [LoggerMessage(Level = LogLevel.Information, Message = "hello {Name}")]
            public static partial void Hello(ILogger logger, string name);
        }

        [ApiController("framed")]
        public sealed class Rows
        {
            [Post("save")]
            public Task<Outcome<Row>> Save(Put put) => throw new NotImplementedException();

            [Get("find")]
            public Task<Outcome<Row>> Find(int id) => throw new NotImplementedException();
        }
        """;

    internal const string FrameworkProject = """
        <Project Sdk="Microsoft.NET.Sdk.Web">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <OutputType>Library</OutputType>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <NuGetAudit>false</NuGetAudit>
            __PROPERTIES__
          </PropertyGroup>
          <ItemGroup>
            <Compile Remove="gen/**" />
            <PackageReference Include="Neemle.ApiLite" Version="__VERSION__" />
          </ItemGroup>
        </Project>
        """;

    // Peer types nobody uses: typeof of a generated type in [JsonConverter], [JsonDerivedType] and a partial member.
    internal const string Unused = """
        namespace Supplied
        {
            public sealed class Converter : System.Text.Json.Serialization.JsonConverter<PackConsumer.Unused.Money>
            {
                public override PackConsumer.Unused.Money Read(
                    ref System.Text.Json.Utf8JsonReader reader, System.Type type,
                    System.Text.Json.JsonSerializerOptions options) => new(reader.GetDecimal());

                public override void Write(
                    System.Text.Json.Utf8JsonWriter writer, PackConsumer.Unused.Money value,
                    System.Text.Json.JsonSerializerOptions options) => writer.WriteNumberValue(value.V);
            }

            public sealed class Extra : PackConsumer.Unused.Base { }
        }
        """;

    internal const string UnusedHost = """
        using System.Text.Json.Serialization;
        using Neemle.ApiLite;

        namespace PackConsumer.Unused;

        [JsonConverter(typeof(Supplied.Converter))]
        public readonly record struct Money(decimal V);

        [JsonDerivedType(typeof(Supplied.Extra), "extra")]
        public class Base { }

        [ApiController("unused")]
        public sealed class Rows
        {
            [Get("find")]
            public Task<Outcome<int>> Find() => throw new NotImplementedException();
        }
        """;
}

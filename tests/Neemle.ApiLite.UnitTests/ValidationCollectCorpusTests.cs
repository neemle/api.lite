using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-153 AC 4: over a fixed corpus of 500 bodies the first collected text is what first-error mode returns, for the
// wire names of both surfaces.
[Trait("Layer", "Unit")]
public sealed class ValidationCollectCorpusTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Text.Json.Serialization;
        using Neemle.ApiLite.Validation;
        namespace Corpus;

        public sealed class Item
        {
            [Required(ErrorMessage = "{Field} is required"), MinLength(2), MaxLength(4), JsonPropertyName("item_code")]
            public string? Code { get; set; }

            [Minimum(1), Maximum(5)] public int Amount { get; set; }
        }

        public sealed class Owner
        {
            [Required, Email] public string? Mail { get; set; }
            [Valid] public Item? Main { get; set; }
        }

        public sealed class Order
        {
            [Required, Pattern("^[a-z]+$")] public string? Ref { get; set; }
            [OneOf("a", "b")] public string? Kind { get; set; }
            [Valid, JsonPropertyName("the_owner")] public Owner? Owner { get; set; }
            [MaxItems(3), Valid] public List<Item>? Lines { get; set; }
            [Valid] public Item?[]? Spare { get; set; }
            [Valid] public IReadOnlyCollection<Item>? Counted { get; set; }
            [Valid, Check(nameof(Known))] public IReadOnlyList<Item>? Extra { get; set; }
            [Check(nameof(Told))] public string? Note { get; set; }

            public static bool Known(IReadOnlyList<Item>? value) => value is null || value.Count != 2;

            public static string? Told(string? value) => value == "bad" ? "the note is bad" : null;
        }

        public static class Bodies
        {
            public static List<Order> Build()
            {
                var random = new Random(72);
                return Enumerable.Range(0, 500).Select(_ => One(random)).ToList();
            }

            private static bool Rare(Random random) => random.Next(10) == 0;

            private static string? Text(Random random, string good, params string?[] bad) =>
                Rare(random) ? bad[random.Next(bad.Length)] : good;

            private static Item? Line(Random random) => Rare(random)
                ? null
                : new Item
                {
                    Code = Text(random, "abc", "a", "abcde", null, ""),
                    Amount = Rare(random) ? random.Next(2) * 6 : 3,
                };

            private static List<Item>? Lines(Random random) => random.Next(3) == 0
                ? null
                : Enumerable.Range(0, Rare(random) ? 4 : random.Next(3)).Select(_ => Line(random)!).ToList();

            private static Order One(Random random) => new()
            {
                Ref = Text(random, "abc", "A1", null),
                Kind = Text(random, "a", "z"),
                Owner = random.Next(3) == 0
                    ? null
                    : new Owner { Mail = Text(random, "a@bc.de", "no", null), Main = Line(random) },
                Lines = Lines(random),
                Spare = Lines(random)?.ToArray(),
                Counted = Lines(random),
                Extra = Lines(random),
                Note = Text(random, "fine", "bad"),
            };
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() => GeneratorCompileHarness.EmitAndLoad(
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Corpus", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = "list",
            }),
            new ValidationGenerator())));

    [Theory(DisplayName = "[SEC][UC-027] over 500 fixed bodies the first collected text is the first-error text")]
    [InlineData("Validate", "Collect")]
    [InlineData("ValidateRest", "CollectRest")]
    public void The_first_text_agrees_over_the_corpus(string validate, string collect)
    {
        var order = Built.Value.GetType("Corpus.Order")!;
        var validation = Built.Value.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!;
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var first = validation.GetMethod(validate, flags, [order])!;
        var all = validation.GetMethod(collect, flags, [order, typeof(ValidationErrorSink)])!;
        var bodies = ((System.Collections.IEnumerable)Built.Value.GetType("Corpus.Bodies")!.GetMethod("Build")!
            .Invoke(null, null)!).Cast<object>().ToArray();
        var refused = 0;

        foreach (var body in bodies)
        {
            var sink = new ValidationErrorSink();
            all.Invoke(null, [body, sink]);
            var expected = (string?)first.Invoke(null, [body]);
            Assert.Equal(expected, sink.Errors.FirstOrDefault()?.Message);
            if (expected is not null) refused++;
        }

        Assert.Equal(500, bodies.Length);
        // The corpus holds both answers, so neither side of the comparison is vacuous.
        Assert.InRange(refused, 1, 499);
    }
}

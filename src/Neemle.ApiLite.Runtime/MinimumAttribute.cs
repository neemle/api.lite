namespace Neemle.ApiLite.Validation;

    // A body number is at least the bound (inclusive). Takes byte, sbyte, short, ushort, int, uint, long, ulong, float,
    // double and decimal, and the nullable of each; a nullable member that is null passes ([Required] refuses it).
    [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
    public sealed class MinimumAttribute : System.Attribute
    {
        public MinimumAttribute(long minimum) { }

        public MinimumAttribute(double minimum) { }

        public string? ErrorMessage { get; set; }

        public string? Code { get; set; }
    }

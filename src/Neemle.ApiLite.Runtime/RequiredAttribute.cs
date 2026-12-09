namespace Neemle.ApiLite.Validation;

    [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
    public sealed class RequiredAttribute : System.Attribute
    {
        public string? ErrorMessage { get; set; }

        public string? Code { get; set; }
    }

namespace Neemle.ApiLite;

    [System.AttributeUsage(System.AttributeTargets.Class)]
    public sealed class ApiControllerAttribute : System.Attribute
    {
        public ApiControllerAttribute(string prefix = "") { Prefix = prefix; }
        public string Prefix { get; }
        public bool Versioned { get; set; }
        public bool SkipTenantResolution { get; set; }
        public bool SkipResourceGates { get; set; }
    }

namespace Neemle.ApiLite;

// The gRPC options. Path is empty by default, because stock clients call the root.
public sealed class GrpcOptions : ProtocolOptions
{
    public GrpcOptions() : base("")
    {
    }
}

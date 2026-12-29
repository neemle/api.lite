// APIL-226 (APIL-144 P2): the SOAP server written by hand in the shape the generator would write. Probe, never merge.
// No package beyond the shared framework. SoapRuntime.cs is the part the runtime would hold, OrdersSoap.g.cs and
// OrdersContract.g.cs the parts the generator would write.
using Probe;

var app = WebApplication.CreateSlimBuilder(args).Build();
RequestDelegate orders = context => SoapEndpoint.HandleAsync(context, OrdersSoap.Service, senderFaultStatus: 400);
app.MapMethods("/soap/Orders", ["GET", "POST"], orders);

// Observation only, no part of the shape under test and in no pass case: the same service, but a SOAP 1.2 Sender fault
// is answered with HTTP 500. It tells ARCH what a client does with the other status, should 400 not be read.
RequestDelegate alternative = context => SoapEndpoint.HandleAsync(context, OrdersSoap.Service, senderFaultStatus: 500);
app.MapMethods("/observe/sender-500/Orders", ["GET", "POST"], alternative);

app.Run();

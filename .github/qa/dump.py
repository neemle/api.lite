import sys

path = sys.argv[1] + "/src/Neemle.ApiLite.Generator/ApiGenerator.cs"
old = 'spc.AddSource("ApiLite.Endpoints.g.cs", EndpointEmit.Render(asmToken, b, actions));'
new = """var __rendered = EndpointEmit.Render(asmToken, b, actions);
#pragma warning disable RS1035
        var __into = System.Environment.GetEnvironmentVariable("QA_DUMP");
        if (__into is not null)
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(__into, System.Guid.NewGuid().ToString("N")), __rendered.ToString());
#pragma warning restore RS1035
        spc.AddSource("ApiLite.Endpoints.g.cs", __rendered);"""
with open(path, encoding="utf-8") as source:
    text = source.read()
if text.count(old) != 1:
    sys.exit("dump: the AddSource line is not there once")
with open(path, "w", encoding="utf-8") as source:
    source.write(text.replace(old, new))

#!/usr/bin/env bash
set -u
for side in old new; do
  rm -rf /work/app /work/.nuget
  mkdir -p /work/app
  cp /qa/app/App.cs /work/app/
  printf '%s\n' '<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><TargetFramework>net10.0</TargetFramework>' \
    '<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><AssemblyName>Acme.Shop</AssemblyName>' \
    '<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>' \
    '<CompilerGeneratedFilesOutputPath>gen</CompilerGeneratedFilesOutputPath></PropertyGroup>' \
    '<ItemGroup><Compile Remove="gen/**" /><PackageReference Include="Neemle.ApiLite" Version="0.1.0-pre.12" />' \
    '</ItemGroup></Project>' > /work/app/Qa.csproj
  printf '%s\n' '<?xml version="1.0" encoding="utf-8"?>' '<configuration><packageSources><clear />' \
    "<add key=\"local\" value=\"/feeds/$side\" />" \
    '<add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources><packageSourceMapping>' \
    '<packageSource key="local"><package pattern="Neemle.ApiLite" /></packageSource>' \
    '<packageSource key="nuget.org"><package pattern="*" /></packageSource>' \
    '</packageSourceMapping></configuration>' > /work/app/nuget.config
  cd /work/app
  export NUGET_PACKAGES=/work/.nuget
  dotnet build Qa.csproj -c Release -nologo -tl:off > build.log 2>&1
  echo "BUILD $side EXIT $?"
  grep -E ': error |APILITE' build.log | sort -u | cut -c1-400
  mkdir -p /work/out/$side
  cp -r gen /work/out/$side/gen
  cd bin/Release/net10.0
  ASPNETCORE_URLS=http://127.0.0.1:5123 dotnet Acme.Shop.dll > /work/out/$side/run.log 2>&1 &
  pid=$!
  for _ in $(seq 1 60); do curl -s -o /dev/null http://127.0.0.1:5123/openapi.json && break; sleep 1; done
  line='{"id":"0f8fad5b-d9cb-469f-a165-70867728950e","code":"c","sku":"s"}'
  order='{"id":"0f8fad5b-d9cb-469f-a165-70867728950e","title":"t","lines":['"$line"']}'
  {
    curl -s http://127.0.0.1:5123/openapi.json
    echo
    for call in "lines|[$line]" "lines|[{\"id\":\"0f8fad5b-d9cb-469f-a165-70867728950e\"}]" "|$order" \
        "all|[$order]" "summary|[$line]"; do
      route="${call%%|*}"
      curl -s -w " [%{http_code}]\n" -H 'content-type: application/json' --data "${call#*|}" \
        "http://127.0.0.1:5123/api/v1/orders${route:+/$route}"
    done
  } > /work/out/$side/rest.txt
  kill $pid
  wait $pid 2>/dev/null
done
echo "GENERATED FILES old=$(find /work/out/old/gen -type f | wc -l) new=$(find /work/out/new/gen -type f | wc -l)"
find /work/out/new/gen -type f -name '*.cs' | sed 's#/work/out/new/gen/##' | sort
if diff -r /work/out/old/gen /work/out/new/gen; then echo "GENERATED identical"; else echo "GENERATED DIFFERENT"; fi
if diff /work/out/old/rest.txt /work/out/new/rest.txt; then echo "REST identical"; else echo "REST DIFFERENT"; fi
tail -n +2 /work/out/new/rest.txt
echo "OPENAPI bytes $(head -1 /work/out/new/rest.txt | wc -c)"
true

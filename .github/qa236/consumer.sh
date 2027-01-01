#!/usr/bin/env bash
# QA probe of APIL-236, never merged: a consumer project built against the packed package, in both generator modes.
set -u
cd /src
dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1 > /tmp/pack.log 2>&1 \
  || { cat /tmp/pack.log; exit 1; }

markers='namespace Neemle.ApiLite
{
    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class GrpcAttribute : System.Attribute;

    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class SoapAttribute : System.Attribute;
}'

controller() {
  printf '%s\n' 'using System.Threading.Tasks;' 'using Neemle.ApiLite;' 'namespace Shop {' \
    '[ApiController("orders")]' 'public sealed class OrdersController {' "$1" \
    ' public Task<Outcome<string>> Read() => Task.FromResult(Outcome<string>.Ok("a")); }' "${2:-}" '}'
}

for scenario in unmarked valid noverb stj stray; do
  for pre in false true; do
    dir=/tmp/consumer-$scenario-$pre
    rm -rf "$dir" && mkdir -p "$dir"
    cat > "$dir/nuget.config" <<EOF
<configuration><packageSources><clear /><add key="local" value="/src/artifacts" />
<add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>
EOF
    cat > "$dir/Consumer.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>
  <ItemGroup><PackageReference Include="Neemle.ApiLite" Version="0.1.0-pre.12" /></ItemGroup>
</Project>
EOF
    echo 'System.Console.WriteLine("ok");' > "$dir/Program.cs"
    echo "$markers" > "$dir/Markers.cs"
    extra=()
    case $scenario in
      unmarked) controller '[Get("one")]' > "$dir/Shop.cs" ;;
      valid)    controller '[Grpc] [Soap] [Get("one")]' > "$dir/Shop.cs" ;;
      noverb)   controller '[Get("one")]' ' public class Other { [Grpc] public void A() { } }' > "$dir/Shop.cs" ;;
      stj)      controller '[Grpc] [Get("one")]' > "$dir/Shop.cs"; extra=(-p:ApiLiteJson=stj) ;;
      stray)    controller '[Get("one")]' ' [System.Obsolete] public void Stray() { }' > "$dir/Shop.cs" ;;
    esac
    NUGET_PACKAGES=/tmp/qa-nuget dotnet build "$dir/Consumer.csproj" -p:ApiLitePreCompile=$pre "${extra[@]}" \
      > "$dir/build.log" 2>&1
    code=$?
    echo "=== QA consumer scenario=$scenario precompile=$pre exit=$code"
    grep -E 'error |Unhandled|Exception|PRECOMPILE|APILITE|Warn|Build succeeded' "$dir/build.log" \
      | sed "s#$dir#<dir>#g" | sort -u | cut -c1-330 | head -14
  done
done

#!/usr/bin/env bash
# THROWAWAY (APIL-40 option G probe).
set -uo pipefail
cd "$(dirname "$0")/.."
root="$PWD"; out="$(mktemp -d)"
export DOTNET_CLI_UI_LANGUAGE=en
dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1 2>&1 | grep -E ' error |Successfully created' | sort -u | head -20

# label, project, extra args; keeps the project's obj when FRESH=0
build() {
  local label="${1:?}" project="${2:?}"; shift 2
  local dir; dir="$(dirname "$project")"
  [ "${FRESH:-1}" = 1 ] && rm -rf "${dir:?}/bin" "${dir:?}/obj"
  local log="${out:?}/$label.log" start end
  start=$(date +%s.%N)
  dotnet build "$project" -c Release -nodeReuse:false -p:UseSharedCompilation=false -v:n "$@" > "$log" 2>&1
  local code=$?
  end=$(date +%s.%N)
  echo "CASE $label exit=$code seconds=$(echo "$end - $start" | bc)"
  grep -oE '(warning|error) (APILITE[0-9]+|CS[0-9]+|PRECOMPILE[0-9]+|MSB[0-9]+)[^\[]*' "$log" | sed -E 's#'"$root"'/##g' | grep -vE 'warning CS(8618|1591|8602|8604|8601|8603)' | sort -u | cut -c 1-330 | head -12 | sed "s/^/$label /"
  grep -oE 'ApiLiteRunner : (PEERS|PHASES|GENERATE|warning|error)[^\[]*' "$log" | sort -u | cut -c 1-420 | sed "s/^/$label /"
  rm -rf "${out:?}/${label:?}.gen"
  cp -r "$dir/obj/Release/net10.0/generated/Neemle.ApiLite.Generator" "$out/$label.gen" 2>/dev/null || mkdir -p "$out/$label.gen"
}
same() { # title a b
  if diff -r "$out/$2.gen" "$out/$3.gen" > "$out/diff.txt" 2>&1; then echo "SAME $1 ($(find "$out/$2.gen" -type f | wc -l) files)"
  else echo "DIFF $1"; grep -E '^(<|>|Only|diff)' "$out/diff.txt" | cut -c 1-200 | head -6 | sed "s|^|DIFF $1 ::|"; fi
}

P=-p:ApiLitePreCompile=true
OFF=-p:ApiLitePreCompileReadPeers=false
H=qa40/host/Host.csproj
for c in P1 P2 ADD; do
  build "$c-twin" $H -p:Case=$c -p:Twin=true $P
  build "$c-read" $H -p:Case=$c $P
  build "$c-off" $H -p:Case=$c $P $OFF
  same "$c read=twin" "$c-read" "$c-twin"
  same "$c off=twin(should-differ)" "$c-off" "$c-twin"
done
for c in P3 REACT OSC; do build "$c-read" $H -p:Case=$c $P; done
for pair in "DEMO demo/ApiLiteDemo.csproj" "FW qa40/fw/Fw.csproj"; do
  set -- $pair
  build "$1-off" "$2" $P $OFF
  build "$1-read" "$2" $P
  same "$1 read=off" "$1-read" "$1-off"
done

# the real parallel project's generator (public), packed from its main
if dotnet pack linq/src/Package/Package.csproj -c Release -o "$root/qa40/linqfeed" > "$out/linqpack.log" 2>&1; then
  ver=$(ls qa40/linqfeed/Neemle.LinqLite.*.nupkg | head -1 | sed -E 's/.*Neemle\.LinqLite\.(.*)\.nupkg/\1/')
  echo "LINQ packed $ver"
  build LINQ-off qa40/linq/Linq.csproj -p:LinqVersion=$ver $P $OFF
  build LINQ-read qa40/linq/Linq.csproj -p:LinqVersion=$ver $P
  build LINQ-incompiler qa40/linq/Linq.csproj -p:LinqVersion=$ver
  same "LINQ read=off" LINQ-read LINQ-off
else
  echo "LINQ pack failed"; grep -E 'error' "$out/linqpack.log" | head -5
fi

# the CS9144 of the framework host against unmodified main
rm -rf "${root:?}/main/artifacts"
( cd main && dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1 > "$out/mainpack.log" 2>&1 )
mkdir -p main/qa40
cp -r qa40/fw qa40/Directory.Build.props qa40/Directory.Build.targets main/qa40/
build MAIN-FW-precompile main/qa40/fw/Fw.csproj $P

bash qa40/big.sh qa40/host/Big.cs
for n in 1 2; do
  build "BIG-off$n" $H -p:Case=BASE -p:Twin=true $P $OFF
  build "BIG-read$n" $H -p:Case=BASE -p:Twin=true $P
done

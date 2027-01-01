#!/usr/bin/env bash
set -u
mkdir -p /work/refused /work/legit
for app in pairs; do
  cp /src/qa/common/* "/work/$app/"
  cp /src/qa/$app/Controllers.cs "/work/$app/"
  printf '%s\n' '<?xml version="1.0" encoding="utf-8"?>' '<configuration><packageSources><clear />' \
    '<add key="local" value="/src/artifacts" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" />' \
    '</packageSources><packageSourceMapping><packageSource key="local"><package pattern="Neemle.ApiLite" />' \
    '</packageSource><packageSource key="nuget.org"><package pattern="*" /></packageSource>' \
    '</packageSourceMapping></configuration>' > "/work/$app/nuget.config"
done

build() {
  local app="$1" label="$2"
  shift 2
  cd "/work/$app"
  rm -rf bin obj
  echo "################ $app $label $*"
  dotnet build Qa.csproj -c Release -nologo -tl:off "$@" > "/work/$app-$label.log" 2>&1
  echo "EXIT $?"
  grep -E ': (error|warning) ' "/work/$app-$label.log" \
    | sed -E 's/ \[[^]]*\]$//' | sort -u > "/work/$app-$label.diag"
  cat "/work/$app-$label.diag"
  echo "errors=$(grep -c ': error ' "/work/$app-$label.diag")"
  tail -30 "/work/$app-$label.log" | cut -c1-600
}

parity() {
  local app="$1" left="$2" right="$3"
  echo "################ parity $app $left vs $right"
  if diff <(grep APILITE "/work/$app-$left.diag") <(grep APILITE "/work/$app-$right.diag"); then
    echo "PARITY equal, $(grep -c APILITE "/work/$app-$left.diag") APILITE lines"
  else
    echo "PARITY DIFFERENT"
  fi
}

serve() {
  local app="$1" assembly="$2"
  cd "/work/$app/bin/Release/net10.0" || { echo "NOT BUILT"; return; }
  ASPNETCORE_URLS=http://127.0.0.1:5123 dotnet "$assembly.dll" > "/work/$app-run.log" 2>&1 &
  local pid=$!
  for _ in $(seq 1 60); do curl -s -o /dev/null http://127.0.0.1:5123/openapi.json && break; sleep 1; done
  for route in exports/file exports/ctx cyr over/0f8fad5b-d9cb-469f-a165-70867728950e 'over?page=2' orders/search \
      orders/legacy orders/link customers products admin/orders; do
    echo "GET /api/v1/$route -> $(curl -s -w ' [%{http_code}]' "http://127.0.0.1:5123/api/v1/$route")"
  done
  kill "$pid"
  head -20 "/work/$app-run.log"
}

build pairs compiler
cd /work/pairs/bin/Release/net10.0
ASPNETCORE_URLS=http://127.0.0.1:5123 dotnet Acme.Shop.dll > /work/pairs-run.log 2>&1 &
for _ in $(seq 1 60); do curl -s -o /dev/null http://127.0.0.1:5123/openapi.json && break; sleep 1; done
echo "GET /api/v1/pairs -> $(curl -s -w ' [%{http_code}]' http://127.0.0.1:5123/api/v1/pairs)"
echo "OPENAPI $(curl -s http://127.0.0.1:5123/openapi.json)"
kill %1
head -20 /work/pairs-run.log
true

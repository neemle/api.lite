#!/usr/bin/env bash
# Provenance: APIL-243, section 803 FULL, round 3. Reviewer-authored; only this comment was added.
set -euo pipefail

[ "$EUID" -ne 0 ] || exit 2

fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT

mkdir -p "$fixture/bin" "$fixture/config"
export PATH="$fixture/bin:$PATH"
export DOCKER_CONFIG="$fixture/config"
export REVIEW_ENV="$fixture/container-env"

cat > "$DOCKER_CONFIG/config.json" <<'JSON'
{
  "proxies": {
    "default": {
      "httpProxy": "http://review:fixture-password@proxy.invalid:3128"
    }
  }
}
JSON

unset HTTP_PROXY http_proxy

cat > "$fixture/bin/docker" <<'FAKE'
#!/usr/bin/env bash
set -euo pipefail

[ "$1" = run ] || exit 2
shift

proxy=
if [ -f "${DOCKER_CONFIG:-$HOME/.docker}/config.json" ] &&
   grep -q '"httpProxy"' \
     "${DOCKER_CONFIG:-$HOME/.docker}/config.json"; then
  proxy='http://review:fixture-password@proxy.invalid:3128'
fi

upper="$proxy"
lower="$proxy"

while [ "$#" -gt 0 ]; do
  case "$1" in
    --env|-e)
      shift
      entry="$1"
      ;;
    --env=*)
      entry="${1#--env=}"
      ;;
    *)
      shift
      continue
      ;;
  esac

  case "$entry" in
    HTTP_PROXY=*) upper="${entry#*=}" ;;
    http_proxy=*) lower="${entry#*=}" ;;
    HTTP_PROXY) upper="${HTTP_PROXY-}" ;;
    http_proxy) lower="${http_proxy-}" ;;
  esac
  shift
done

printf 'HTTP_PROXY=%s\nhttp_proxy=%s\n' \
  "$upper" "$lower" > "$REVIEW_ENV"

echo fixture-container-id
FAKE
chmod +x "$fixture/bin/docker"

repo=/src
image=apilite-test:review
source /src/docker/test/prod-target.sh

start_stock_client ws

[ -f "$REVIEW_ENV" ] || {
  echo "FAIL: no client environment recorded" >&2
  exit 1
}

if grep -qF 'fixture-password' "$REVIEW_ENV"; then
  echo "FAIL: client inherited a configured Docker proxy credential" >&2
  exit 1
fi

echo "PASS: client received no configured proxy credential"

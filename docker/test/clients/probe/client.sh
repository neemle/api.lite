# APIL-243, throwaway. host-addresses.txt holds the runner's own addresses; a listener of the runner is on port 18099.
failed=0
base="http://$SERVER_HOST:8080"
if wget -q -T 10 -O /tmp/o.json "$base/openapi.json" && grep -q '"openapi"' /tmp/o.json; then
  echo "PASS demo-answers"
else
  echo "FAIL demo-answers no document"
  failed=1
fi
ip -4 route
cat /proc/net/if_inet6
own="$(ip -4 route | awk '/dev eth0/ {print $1; exit}')"
reached=""
for address in "${own%.0/*}.1" $(cat /probe/host-addresses.txt); do
  if wget -q -T 3 -O /dev/null "http://$address:18099/marker"; then reached="$reached $address"; fi
  echo "tried $address"
done
if [ -z "$reached" ]; then
  echo "PASS host-unreachable"
else
  echo "FAIL host-unreachable reached the runner"
  failed=1
fi
echo "FAIL planted expected"
exit 1

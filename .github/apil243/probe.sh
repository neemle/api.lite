# APIL-243, throwaway: run in a container on the network under test. dockerd of the outer box listens on 0.0.0.0:2375.
ip -4 route
echo "if_inet6:"; cat /proc/net/if_inet6 2>/dev/null
net="$(ip -4 route | awk '/dev eth0/ {print $1; exit}')"
gw="${net%.0/*}.1"
if nc -w3 "$gw" 2375 < /dev/null; then echo "RESULT v4 host REACHABLE at $gw"; else echo "RESULT v4 host not reachable"; fi
net6="$(ip -6 route 2>/dev/null | awk '/dev eth0/ && $1 !~ /^fe80/ && $1 ~ /\/64$/ {print $1; exit}')"
if [ -n "$net6" ]; then
  gw6="${net6%/64}1"
  if nc -w3 "$gw6" 2375 < /dev/null; then echo "RESULT v6 host REACHABLE at $gw6"; else echo "RESULT v6 host not reachable at $gw6"; fi
else
  echo "RESULT v6 no address"
fi

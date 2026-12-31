# QA proof for APIL-243, throwaway: each mutant of the step must turn tests/shell/stock-clients.sh red. Never merged.
import os
import shutil
import subprocess
import sys
import tempfile

TARGET = "docker/test/prod-target.sh"
RUNNER = "docker/test/run.sh"

# name, file, text in the file (exactly once), text that replaces it, expected to be caught
MUTANTS = [
    ("cleanup keeps the clients", TARGET,
     "  remove_stock_clients\n  remove_prod_container\n", "  remove_prod_container\n", True),
    ("demo removed before the clients", TARGET,
     "  remove_stock_clients\n  remove_prod_container\n", "  remove_prod_container\n  remove_stock_clients\n", True),
    ("cleanup of the clients never set", TARGET, "  target_cleanup=remove_prod_and_clients\n", "", True),
    ("network with a route out", TARGET, "client_network_options=(--internal ", "client_network_options=(", True),
    ("IPv4 isolation dropped", TARGET, " -o com.docker.network.bridge.gateway_mode_ipv4=isolated", "", True),
    ("IPv6 isolation dropped", TARGET, "-o com.docker.network.bridge.gateway_mode_ipv6=isolated)", ")", True),
    ("network made without the address check", TARGET, '  create_client_network "$network"\n',
     '  docker network create "${client_network_options[@]}" "$network" > /dev/null\n', True),
    ("CRLF not read as LF", TARGET, '{ sub(/\\r$/, "") }\n', "", True),
    ("client gets a mount", TARGET, "--cap-drop ALL \\\n", "--cap-drop ALL --volume /:/host \\\n", True),
    ("client gets a variable", TARGET, "--cap-drop ALL \\\n", "--cap-drop ALL --env CI_TOKEN=x \\\n", True),
    ("client keeps its capabilities", TARGET, "--cap-drop ALL \\\n", "\\\n", True),
    ("configured proxy reaches the client", TARGET, '"${client_no_proxy[@]}" --env', "--env", True),
    ("one proxy variable left to the configuration", TARGET, " --env all_proxy=)", ")", True),
    ("missing case not reported", TARGET,
     "for (id in listed) if (!(id in seen))", "for (id in listed) if (0)", True),
    ("any reason accepted", TARGET, "else if (why != expected[id])", "else if (0)", True),
    ("timeout not reported", TARGET,
     'if (status == "timeout") bad(', 'if (status == "timeout") print(', True),
    ("names without the worktree", TARGET,
     "printf 'apilite-client-%s-%s' \"$(target_ident)\" \"$1\"", "printf 'apilite-client-x-%s' \"$1\"", True),
    ("network name without the worktree", TARGET,
     "printf 'apilite-clients-%s' \"$(target_ident)\"", "printf 'apilite-clients'", True),
    ("a failed client is forgotten", TARGET,
     'run_stock_client "$name" || failed=1', 'run_stock_client "$name" || true', True),
    ("the stage runs no client", RUNNER,
     'if [ "$stage" = curl-prod ]; then run_stock_clients; fi\n', "", True),
    ("no removal of what a killed run left", TARGET,
     "  # What a run that was killed left behind.\n  remove_stock_clients\n"
     '  docker network rm "$network" > /dev/null 2>&1 || true\n', "", True),
]


def run_test(tree):
    done = subprocess.run(["bash", os.path.join(tree, "tests/shell/stock-clients.sh")],
                          capture_output=True, text=True, timeout=600)
    lines = [line for line in (done.stdout + done.stderr).splitlines() if line.startswith(("FAIL", "PASS stock"))]
    return done.returncode, lines[:1]


def copy_tree():
    tree = tempfile.mkdtemp()
    for part in ("docker", "tests/shell"):
        shutil.copytree(part, os.path.join(tree, part))
    return tree


status, lines = run_test(copy_tree())
print(f"QA mutant baseline: exit {status} {lines}")
unexpected = 0 if status == 0 else 1
for name, path, old, new, expected in MUTANTS:
    tree = copy_tree()
    file = os.path.join(tree, path)
    with open(file, encoding="utf-8") as handle:
        text = handle.read()
    if text.count(old) != 1:
        print(f"QA mutant '{name}': NOT APPLIED ({text.count(old)} matches)")
        unexpected += 1
        continue
    with open(file, "w", encoding="utf-8") as handle:
        handle.write(text.replace(old, new))
    status, lines = run_test(tree)
    caught = status != 0
    mark = "as expected" if caught == expected else "UNEXPECTED"
    unexpected += caught != expected
    print(f"QA mutant '{name}': {'caught' if caught else 'SURVIVED'} ({mark}) {lines}")
print(f"QA mutants finished, unexpected: {unexpected}")
sys.exit(1 if unexpected else 0)

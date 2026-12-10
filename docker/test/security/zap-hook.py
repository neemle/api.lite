# Loaded by zap-api-scan.py (--hook=/zap/hook/zap-hook.py) inside the ZAP container of stage dast (docker/test/dast.sh).
# The demo answers every route that needs a user with 401 unless the request carries its fixed bearer token
# (demo/Auth.cs,
# the same token the curl suite sends: docker/test/curl/lib.sh), so a scan without it would test the refusal and nothing
# behind it. This rule puts the token on every request ZAP sends. The token is the public constant of a demo, not a
# secret;
# dast.sh checks that it is still the one in demo/Auth.cs before the scan starts and passes it in DEMO_TOKEN.
import os


def zap_started(zap, target):
    zap.replacer.add_rule(
        description='demo bearer token',
        enabled='true',
        matchtype='REQ_HEADER',
        matchregex='false',
        matchstring='Authorization',
        replacement='Bearer ' + os.environ['DEMO_TOKEN'],
    )

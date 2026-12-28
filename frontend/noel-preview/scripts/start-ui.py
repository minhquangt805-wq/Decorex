#!/usr/bin/env python3
"""Start the portable Noël UI against a separately started loopback demo API.

No third-party packages, database connection string or provider credentials needed.
"""
import argparse
import json
import os
import subprocess
import sys
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.request import ProxyHandler, HTTPRedirectHandler, build_opener

API_PORTS = (5088, 5099, 15199)
UI_PORTS = (3091, 3092, 13092)
BASE = Path(__file__).resolve().parents[1]


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


# Never use a corporate/inherited HTTP proxy for loopback or follow a redirect.
opener = build_opener(ProxyHandler({}), NoRedirect())


def check_api(port, expect_catalog=None, expect_occasions=None):
    base = f"http://127.0.0.1:{port}"
    def read(path):
        with opener.open(base + path, timeout=15) as response:
            if response.status != 200:
                raise RuntimeError(f"{path}: HTTP {response.status}")
            return response.read()
    read("/health/ready")
    catalog = json.loads(read("/api/v1/catalog/products?pageSize=1"))
    occasions = json.loads(read("/api/v1/catalog/occasions"))
    number = catalog.get("totalCount")
    occasion_number = len(occasions if isinstance(occasions, list) else occasions.get("items", []))
    if not isinstance(number, int) or number <= 0:
        raise RuntimeError("The preview API has no published demo products; initialize the branch's synthetic seed.")
    if expect_catalog is not None and number != expect_catalog:
        raise RuntimeError(f"Expected {expect_catalog} published products, got {number}. Verify the selected demo database.")
    if expect_occasions is not None and occasion_number != expect_occasions:
        raise RuntimeError(f"Expected {expect_occasions} occasions, got {occasion_number}. Verify the selected demo database.")
    print(f"Loopback API ready: {number} published products; {occasion_number} occasions.", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--api-port", type=int, choices=API_PORTS, default=5099)
    parser.add_argument("--ui-port", type=int, choices=UI_PORTS, default=3092)
    parser.add_argument("--expect-catalog", type=int)
    parser.add_argument("--expect-occasions", type=int)
    parser.add_argument("--synthetic-handoff", action="store_true", help="Enable guarded synthetic-hand-off test marker.")
    parser.add_argument("--verify-only", action="store_true", help="Check the demo API and bundled UI, but do not launch the server.")
    parser.add_argument("--rebuild", action="store_true", help="Rebuild the self-contained HTML from bundled local sources.")
    args = parser.parse_args()
    try:
        check_api(args.api_port, args.expect_catalog, args.expect_occasions)
        if args.synthetic_handoff:
            marker = json.loads((BASE.parents[1] / "handoff/.runtime/local.json").read_text())
            if marker.get("apiPort") != args.api_port or marker.get("uiPort") != args.ui_port:
                raise RuntimeError("Synthetic test runtime marker does not match selected ports.")
            seen = set()
            page = 1
            while True:
                with opener.open(f"http://127.0.0.1:{args.api_port}/api/v1/catalog/products?page={page}&pageSize=100",timeout=15) as response:
                    result = json.loads(response.read())
                for item in result["items"]:
                    if not item["slug"].startswith("demo-artificial-"):
                        raise RuntimeError("Non-synthetic data found. Refusing mutation test marker.")
                    seen.add(item["id"])
                if page >= result["totalPages"]: break
                page += 1
            if len(seen) != 256:
                raise RuntimeError("Synthetic test requires exactly 256 unique demo products.")
        if args.rebuild:
            subprocess.run([sys.executable, str(BASE / "scripts" / "build-preview.py")], check=True)
        index = BASE / "dist" / "index.html"
        if not index.is_file() or not index.stat().st_size:
            raise RuntimeError("Bundled UI index missing. Verify the clone, or run --rebuild.")
    except (OSError, ValueError, HTTPError, URLError, RuntimeError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"Cannot start Noël preview: {error}\nStart the isolated synthetic API using the repository handoff instructions first.\n")
    if args.verify_only:
        print("Bundled UI present. No server started.")
        return
    env = dict(os.environ, DECOREX_API_PORT=str(args.api_port), DECOREX_UI_PORT=str(args.ui_port), DECOREX_SYNTHETIC_HANDOFF="1" if args.synthetic_handoff else "0")
    print(f"Open http://127.0.0.1:{args.ui_port}/#/products (local demo; no real purchasing).", flush=True)
    try:
        subprocess.run([sys.executable, str(BASE / "scripts" / "serve-preview.py")], env=env, check=True)
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()

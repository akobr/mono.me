"""S5 of the load test (424-244): what an idle API costs its first caller.

Each cycle waits --idle-minutes without sending anything, then sends one timed request (cold) and one right after it
(warm), and writes both as CSV lines to the console and to results/coldstart-<run id>.csv. Run it with always-ready 1
(set A) and then 0 (set C), with nothing else calling the API: pause the Sentry uptime monitor and any availability
test first (README.md, "S5: cold start").

    python coldstart.py --host https://api.2s.42for.net/api --cycles 5 --idle-minutes 20 --scenario s2 --label A

s2 (default) reads a resolved configuration as loadtest-reader (LOADTEST_READER_KEY from the environment, never an
argument); s1 reads the anonymous discovery document. Every request sends X-Load-Test: <run id>.
"""

from __future__ import annotations

import argparse
import csv
import datetime
import json
import os
import sys
import time
from pathlib import Path
from urllib.parse import quote

import requests

HERE = Path(__file__).resolve().parent


def load_catalogue(path: str | None) -> dict:
    candidates = [Path(path)] if path else [HERE / "keys.json", HERE / "data" / "keys.json"]

    for candidate in candidates:
        if candidate.is_file():
            return json.loads(candidate.read_text(encoding="utf-8"))

    sys.exit(f"No key catalogue: looked for {', '.join(str(candidate) for candidate in candidates)}.")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--host", default=os.environ.get("LOCUST_HOST", "https://api.2s.42for.net/api"))
    parser.add_argument("--cycles", type=int, default=5)
    parser.add_argument("--idle-minutes", type=float, default=20.0)
    parser.add_argument("--scenario", choices=("s1", "s2"), default="s2")
    parser.add_argument("--label", default="", help="the sizing set, e.g. A (always-ready 1) or C (always-ready 0)")
    parser.add_argument("--run-id", default=os.environ.get("LOAD_TEST_RUN_ID", ""))
    parser.add_argument("--keys-file", default=os.environ.get("KEYS_FILE"))
    parser.add_argument("--timeout", type=float, default=120.0, help="seconds before a request counts as failed")
    arguments = parser.parse_args()

    if arguments.cycles < 1 or arguments.idle_minutes < 0:
        sys.exit("--cycles must be at least 1 and --idle-minutes not negative.")

    catalogue = load_catalogue(arguments.keys_file)
    now = datetime.datetime.now(datetime.timezone.utc)
    run_id = arguments.run_id or f"coldstart-{arguments.label or 'x'}-{now:%Y%m%d-%H%M}"
    host = arguments.host.rstrip("/")

    session = requests.Session()
    session.headers["X-Load-Test"] = run_id
    session.headers["User-Agent"] = f"2s-load-test/{run_id}"
    session.headers["Accept"] = "application/json"

    if arguments.scenario == "s2":
        key = os.environ.get("LOADTEST_READER_KEY", "").strip()

        if not key:
            sys.exit("LOADTEST_READER_KEY is not set (README.md, 'Local dry run').")

        session.headers["Authorization"] = "ApiKey " + key
        view = f"/v1/{quote(catalogue['Organization'])}/{quote(catalogue['Project'])}/{quote(catalogue['View'])}"
        targets = catalogue["ResolvedKeys"]
        paths = [f"{view}/configuration/{quote(target)}/resolved" for target in targets]
    else:
        paths = ["/v1/auth/configuration"]

    results = HERE / "results"
    results.mkdir(exist_ok=True)
    output = results / f"{run_id}.csv"
    columns = ["run", "label", "cycle", "kind", "sent_utc", "status", "total_ms", "first_byte_ms", "server_date", "path"]

    print(f"S5 run {run_id}: {arguments.cycles} cycle(s), {arguments.idle_minutes} idle minute(s) each, scenario "
          f"{arguments.scenario}, against {host}; writing {output}.", flush=True)
    console = csv.writer(sys.stdout, lineterminator="\n")
    console.writerow(columns)
    sys.stdout.flush()

    with output.open("w", newline="", encoding="utf-8") as stream:
        writer = csv.writer(stream)
        writer.writerow(columns)

        for cycle in range(1, arguments.cycles + 1):
            time.sleep(arguments.idle_minutes * 60)

            for kind in ("cold", "warm"):
                path = paths[(cycle - 1) % len(paths)]
                sent = datetime.datetime.now(datetime.timezone.utc)
                started = time.perf_counter()

                try:
                    with session.get(host + path, timeout=arguments.timeout, stream=True) as response:
                        first_byte = (time.perf_counter() - started) * 1000
                        response.content  # the whole body: total time includes it
                        total = (time.perf_counter() - started) * 1000
                        status = str(response.status_code)
                        server_date = response.headers.get("Date", "")
                except requests.RequestException as exception:
                    first_byte = total = (time.perf_counter() - started) * 1000
                    status = type(exception).__name__
                    server_date = ""

                row = [run_id, arguments.label, cycle, kind, sent.isoformat(timespec="seconds"), status,
                       f"{total:.0f}", f"{first_byte:.0f}", server_date, path]
                writer.writerow(row)
                stream.flush()
                console.writerow(row)
                sys.stdout.flush()

    return 0


if __name__ == "__main__":
    sys.exit(main())

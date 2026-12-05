"""Writes the data set of the load test into data/ (424-244).

The organization loadtest, project perf, view main: 520 annotations, 50 configurations and 75 key/value pairs, in the
folder format of `sform story import` (docs/Platform/Storyteller/export-import.md) plus `key-values.json` for
`sform story kv import` and `keys.json`, the catalogue that locustfile.py and coldstart.py draw their keys from.

Deterministic: only arithmetic on the indices, no random numbers, so a run always writes the same files.

    python generate_data.py           # (re)writes data/
    python generate_data.py --check   # exit 1 when data/ differs from what the generator writes (CI)

Every name is generic and every secret value is a dummy (not-a-secret-...): the data exists only in the test
organization, never in a customer's (decision 10 of docs/Platform/Deployment/decisions.md).
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

ORGANIZATION = "loadtest"
PROJECT = "perf"
VIEW = "main"

SERVICES = 25
TENANTS = 25
WRITE_TARGETS = 20
USAGES_PER_TENANT = 4
CONTEXTS = ("production", "staging")
UNITS = ("api", "worker")

REGIONS = ("swedencentral", "northeurope", "westeurope", "germanywestcentral", "francecentral")
TIERS = ("bronze", "silver", "gold", "platinum")
TEAMS = ("core", "billing", "identity", "search", "insights")
FEATURES = ("audit", "bulkExport", "caching", "darkLaunch", "fastPath", "newPricing", "rateLimits", "webhooks")

DATA_FOLDER = Path(__file__).resolve().parent / "data"


def service(n: int) -> str:
    return f"service-{n:02d}"


def tenant(n: int) -> str:
    return f"tenant-{n:02d}"


def kv_service(n: int) -> str:
    # key/value keys allow letters, digits and _ only (key-values.md, "Keys")
    return f"service_{n:02d}"


def kv_tenant(n: int) -> str:
    return f"tenant_{n:02d}"


def used_services(tenant_number: int) -> list[int]:
    """The services a tenant uses: 4 of the 25, spread so that every service has 4 tenants."""
    return [((tenant_number - 1 + 6 * k) % SERVICES) + 1 for k in range(USAGES_PER_TENANT)]


def build() -> dict[str, object]:
    """Every file of data/ by its path relative to it, as a JSON value."""
    files: dict[str, object] = {}
    annotations: dict[str, dict[str, object]] = {}

    def annotate(key: str, body: dict[str, object]) -> None:
        annotations[key] = body

    for s in range(1, SERVICES + 1):
        team = TEAMS[s % len(TEAMS)]
        annotate(
            f"rst.{service(s)}",
            {
                "Title": f"Service {s:02d}",
                "Description": f"A generated service of the load test, owned by the team {team}.",
                "Labels": ["load-test", f"team-{team}"],
                "Values": {
                    "team": team,
                    "tier": TIERS[s % len(TIERS)],
                    "region": REGIONS[s % len(REGIONS)],
                    "repository": f"https://example.com/load-test/{service(s)}",
                    "onCall": f"{team}-on-call",
                },
            },
        )

        for u, unit in enumerate(UNITS):
            body: dict[str, object] = {
                "Title": f"Service {s:02d} {unit}",
                "Labels": ["load-test", f"unit-{unit}"],
                "Values": {"replicas": 2 + (s + u) % 4, "language": ("csharp", "python")[u]},
            }

            if unit == "api":
                body["UnitType"] = "message"
                body["UnitDefinition"] = f"requests of {service(s)}"
            else:
                body["UnitType"] = "time"
                body["UnitDefinition"] = f"0 */{5 + s % 10} * * * *"

            annotate(f"unt.{service(s)}.{unit}", body)

    for w in range(1, WRITE_TARGETS + 1):
        annotate(
            f"rst.write-{w:02d}",
            {
                "Title": f"Write target {w:02d}",
                "Description": "Written by the S4 scenario of the load test (PUT); its Values change on every write.",
                "Labels": ["load-test", "write-target"],
                "Values": {"run": "seed", "counter": 0},
            },
        )

    for t in range(1, TENANTS + 1):
        annotate(
            f"sbt.{tenant(t)}",
            {
                "Title": f"Tenant {t:02d}",
                "Labels": ["load-test", f"tier-{TIERS[t % len(TIERS)]}"],
                "Values": {
                    "tier": TIERS[t % len(TIERS)],
                    "region": REGIONS[t % len(REGIONS)],
                    "seats": 10 * (1 + t % 7),
                    "contact": f"ops@{tenant(t)}.example.com",
                },
            },
        )

        for c, context in enumerate(CONTEXTS):
            annotate(
                f"cnt.{tenant(t)}.{context}",
                {
                    "Title": f"Tenant {t:02d} {context}",
                    "Labels": ["load-test", f"context-{context}"],
                    "Values": {"region": REGIONS[(t + c) % len(REGIONS)], "critical": context == "production"},
                },
            )

        for index, s in enumerate(used_services(t)):
            annotate(
                f"usg.{tenant(t)}.{service(s)}",
                {
                    "Title": f"Tenant {t:02d} uses service {s:02d}",
                    "Labels": ["load-test"],
                    "Values": {"plan": TIERS[(t + s) % len(TIERS)], "since": f"2026-{1 + (t + s) % 12:02d}-01"},
                },
            )

            for context in CONTEXTS:
                annotate(
                    f"exe.{tenant(t)}.{service(s)}.{context}",
                    {
                        "Title": f"Service {s:02d} for tenant {t:02d} in {context}",
                        "Labels": ["load-test", f"context-{context}"],
                        "Values": {"instances": 1 + (t + s) % 3, "version": f"1.{s}.{t}"},
                    },
                )

            if index == 0:
                for unit in UNITS:
                    annotate(
                        f"uxe.{tenant(t)}.{service(s)}.production.{unit}",
                        {
                            "Title": f"Service {s:02d} {unit} for tenant {t:02d} in production",
                            "Labels": ["load-test", f"unit-{unit}"],
                            "Values": {"enabled": True, "batchSize": 10 * (1 + (t + s) % 5)},
                        },
                    )

    for key, body in annotations.items():
        files[f"annotations/{key}.json"] = body

    configuration_keys: list[str] = []
    staging_keys: list[str] = []

    for s in range(1, SERVICES + 1):
        key = f"rst.{service(s)}"
        configuration_keys.append(key)
        files[f"configurations/{key}.conf.json"] = service_configuration(s)

    for t in range(1, TENANTS + 1):
        s = used_services(t)[0]
        key = f"exe.{tenant(t)}.{service(s)}.production"
        configuration_keys.append(key)
        staging_keys.append(f"exe.{tenant(t)}.{service(s)}.staging")
        files[f"configurations/{key}.conf.json"] = execution_configuration(t, s)

    items: list[dict[str, object]] = []

    for s in range(1, SERVICES + 1):
        items.append(
            {
                "Key": f"{kv_service(s)}.db.host",
                "Protection": "Public",
                "Value": f"{service(s)}.db.load-test.internal",
                "ContentType": "text/plain",
            }
        )
        items.append(
            {
                "Key": f"{kv_service(s)}.db.password",
                "Protection": "Standard",
                "Value": f"not-a-secret-{service(s)}-db-password-0000000000",
            }
        )

    for t in range(1, TENANTS + 1):
        items.append(
            {
                "Key": f"{kv_tenant(t)}.api.token",
                "Protection": "Standard",
                "Value": f"not-a-secret-{tenant(t)}-api-token-00000000000000",
            }
        )

    files["key-values.json"] = {"Format": "2s.key-values.v1", "Items": sorted(items, key=lambda item: str(item["Key"]))}

    write_keys = [f"rst.write-{w:02d}" for w in range(1, WRITE_TARGETS + 1)]
    files["keys.json"] = {
        "Description": "The keys of the load test data set (generate_data.py); locustfile.py and coldstart.py draw from them.",
        "Organization": ORGANIZATION,
        "Project": PROJECT,
        "View": VIEW,
        "ResolvedKeys": configuration_keys + staging_keys,
        "AnnotationKeys": sorted(key for key in annotations if key not in write_keys),
        "DescendantKeys": [f"rst.{service(s)}" for s in range(1, SERVICES + 1)]
        + [f"sbt.{tenant(t)}" for t in range(1, TENANTS + 1)],
        "WriteKeys": write_keys,
    }

    return files


def service_configuration(s: int) -> dict[str, object]:
    """About 2.5 KB of nested settings, with two key/value bindings (a public host, a Standard secret)."""
    team = TEAMS[s % len(TEAMS)]
    return {
        "service": {
            "name": service(s),
            "team": team,
            "description": f"The configuration of the generated service {s:02d} of the load test.",
        },
        "logging": {
            "level": ("Information", "Warning", "Debug")[s % 3],
            "categories": {
                "Microsoft": "Warning",
                "System.Net.Http": "Warning",
                f"LoadTest.{service(s)}": "Information",
            },
            "sampling": {"enabled": True, "percentage": 10 + s % 50},
        },
        "http": {
            "timeoutSeconds": 10 + s % 20,
            "retry": {"maxAttempts": 3, "backoff": "exponential", "baseDelayMs": 200, "maxDelayMs": 5000},
            "circuitBreaker": {"failureRatio": 0.5, "minimumThroughput": 20, "breakSeconds": 30},
            "endpoints": {
                "identity": "https://identity.load-test.internal/v2",
                "billing": "https://billing.load-test.internal/v1",
                "search": "https://search.load-test.internal/v3",
                "notifications": "https://notifications.load-test.internal/v1",
            },
        },
        "db": {
            "host": f"@{kv_service(s)}.db.host",
            "password": f"@{kv_service(s)}.db.password",
            "database": f"{service(s)}-db",
            "pool": {"min": 2, "max": 20 + s, "idleSeconds": 300},
            "commandTimeoutSeconds": 30,
        },
        "cache": {
            "provider": "redis",
            "ttlSeconds": 60 * (1 + s % 10),
            "keyPrefix": f"{service(s)}:",
            "regions": [REGIONS[(s + i) % len(REGIONS)] for i in range(3)],
        },
        "queues": [
            {"name": f"{service(s)}-commands", "maxDeliveryCount": 5, "lockSeconds": 60},
            {"name": f"{service(s)}-events", "maxDeliveryCount": 10, "lockSeconds": 30},
            {"name": f"{service(s)}-dead-letters", "maxDeliveryCount": 1, "lockSeconds": 30},
        ],
        "features": {feature: (s + i) % 3 == 0 for i, feature in enumerate(FEATURES)},
        "limits": {
            "requestsPerMinute": 600 * (1 + s % 5),
            "payloadKb": 256,
            "concurrency": 8 + s % 8,
            "burst": {"size": 50, "refillPerSecond": 10},
        },
        "tags": ["load-test", f"team-{team}", f"tier-{TIERS[s % len(TIERS)]}"],
    }


def execution_configuration(t: int, s: int) -> dict[str, object]:
    """About 1 KB of overrides of a tenant's production execution, with a Standard secret binding."""
    return {
        "tenant": {"name": tenant(t), "tier": TIERS[t % len(TIERS)], "region": REGIONS[t % len(REGIONS)]},
        "apiToken": f"@{kv_tenant(t)}.api.token",
        "db": {"pool": {"max": 40 + t}, "readReplica": t % 2 == 0},
        "logging": {"level": "Warning"},
        "features": {FEATURES[t % len(FEATURES)]: True, FEATURES[(t + 3) % len(FEATURES)]: False},
        "limits": {"requestsPerMinute": 1200 + 100 * t, "concurrency": 16},
        "schedule": {"maintenanceWindow": f"Sun 0{t % 5}:00-0{t % 5 + 1}:00", "timeZone": "Europe/Stockholm"},
        "notifications": {
            "email": f"ops@{tenant(t)}.example.com",
            "webhook": f"https://hooks.{tenant(t)}.example.com/2s/{service(s)}",
            "onFailure": True,
            "onRecovery": t % 2 == 1,
        },
    }


def render(value: object) -> str:
    # the export's format: two spaces, LF line ends, a final new line, no BOM
    return json.dumps(value, indent=2, ensure_ascii=False) + "\n"


def write(files: dict[str, object]) -> None:
    for folder in ("annotations", "configurations"):
        target = DATA_FOLDER / folder
        target.mkdir(parents=True, exist_ok=True)

        for existing in target.glob("*.json"):
            if f"{folder}/{existing.name}" not in files:
                existing.unlink()

    for relative, value in files.items():
        path = DATA_FOLDER / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(render(value).encode("utf-8"))

    annotations = sum(1 for relative in files if relative.startswith("annotations/"))
    configurations = sum(1 for relative in files if relative.startswith("configurations/"))
    print(f"Wrote {annotations} annotations, {configurations} configurations, key-values.json and keys.json to {DATA_FOLDER}.")


def check(files: dict[str, object]) -> int:
    differences: list[str] = []

    for relative, value in files.items():
        path = DATA_FOLDER / relative

        if not path.exists():
            differences.append(f"missing: {relative}")
        elif path.read_bytes().replace(b"\r\n", b"\n") != render(value).encode("utf-8"):
            differences.append(f"different: {relative}")

    for folder in ("annotations", "configurations"):
        for existing in sorted((DATA_FOLDER / folder).glob("*.json")):
            if f"{folder}/{existing.name}" not in files:
                differences.append(f"not generated: {folder}/{existing.name}")

    if differences:
        print("data/ differs from generate_data.py; run it and commit the result:", file=sys.stderr)
        for line in differences[:50]:
            print(f"  {line}", file=sys.stderr)
        return 1

    print(f"data/ matches generate_data.py ({len(files)} files).")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true", help="compare data/ with the generator instead of writing it")
    arguments = parser.parse_args()
    files = build()

    if arguments.check:
        return check(files)

    write(files)
    return 0


if __name__ == "__main__":
    sys.exit(main())

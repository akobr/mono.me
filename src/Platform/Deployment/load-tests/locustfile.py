"""The load test of the 2S Platform API (424-244): the scenarios S1-S4 as Locust user classes.

S1  discovery: GET v1/auth/configuration, anonymous
S2  the resolved configuration read: GET .../configuration/{key}/resolved, as the reader machine
S3  annotation reads: 70 % single, 20 % list (first page), 10 % descendants, as the reader machine
S4  S3 plus 10 % writes (PUT .../annotations/{key} on the write targets rst.write-NN), as the writer machine

Settings, all from the environment (Azure Load Testing passes the YAML's env and secrets as variables):

LOCUST_HOST                  the API base, https://api.2s.42for.net/api (no trailing slash)
LOADTEST_READER_KEY          the API key of loadtest-reader (S2, S3); a secret, never logged
LOADTEST_WRITER_KEY          the API key of loadtest-writer (S4); a secret, never logged
SCENARIOS                    the scenarios to run, e.g. "S2,S3,S4" or "S2:2,S3:1" (name:weight); default all four
RPS_PER_USER                 requests a second of one user (default 1), so users = requests a second
LOAD_PROFILE                 "step" turns on the step shape; anything else (or nothing) runs LOCUST_USERS for
                             LOCUST_RUN_TIME
STEP_STAGES, STEP_SECONDS    the stages in requests a second (default 10,25,50,100) and their length (default 300)
STEP_SPAWN_RATE              users started a second between stages (default 10)
ENGINE_INSTANCES             divides the shape's users (default 1). Keep 1 in Azure Load Testing: it spreads
                             the shape's users over its engines itself (measured 6 December 2026)
THROTTLE_STOP_SECONDS        stop when every second of this window had a 429 or 503 (default 60; 0 turns it off)
LOAD_TEST_RUN_ID             the run id sent in X-Load-Test (default local-<UTC time>)
KEYS_FILE                    the key catalogue (default keys.json next to this file, else data/keys.json)
TARGET_ORGANIZATION, TARGET_PROJECT, TARGET_VIEW   override the catalogue's loadtest / perf / main

Run it locally first (README.md, "Local dry run"):
    locust -f locustfile.py --headless -u 2 -r 2 -t 60s
"""


import collections
import datetime
import itertools
import json
import logging
import os
import random
import sys
import time
from pathlib import Path
from urllib.parse import quote

import gevent
from locust import HttpUser, LoadTestShape, constant_throughput, events, task

LOGGER = logging.getLogger("load-test")

THROTTLING_STATUSES = (429, 503)


def _setting(name: str, default: str = "") -> str:
    value = os.environ.get(name, "").strip()
    return value if value else default


def _number(name: str, default: float) -> float:
    text = _setting(name)

    if not text:
        return default

    try:
        return float(text)
    except ValueError:
        sys.exit(f"{name} must be a number, not '{text}'.")


def _load_catalogue() -> dict:
    here = Path(__file__).resolve().parent
    candidates = [Path(_setting("KEYS_FILE"))] if _setting("KEYS_FILE") else [here / "keys.json", here / "data" / "keys.json"]

    for candidate in candidates:
        if candidate.is_file():
            with candidate.open(encoding="utf-8") as stream:
                return json.load(stream)

    sys.exit(f"No key catalogue: looked for {', '.join(str(path) for path in candidates)}. Run generate_data.py.")


CATALOGUE = _load_catalogue()
ORGANIZATION = _setting("TARGET_ORGANIZATION", CATALOGUE["Organization"])
PROJECT = _setting("TARGET_PROJECT", CATALOGUE["Project"])
VIEW = _setting("TARGET_VIEW", CATALOGUE["View"])
VIEW_PATH = f"/v1/{quote(ORGANIZATION)}/{quote(PROJECT)}/{quote(VIEW)}"

RESOLVED_KEYS: list[str] = CATALOGUE["ResolvedKeys"]
ANNOTATION_KEYS: list[str] = CATALOGUE["AnnotationKeys"]
DESCENDANT_KEYS: list[str] = CATALOGUE["DescendantKeys"]
WRITE_KEYS: list[str] = CATALOGUE["WriteKeys"]

RUN_ID = _setting("LOAD_TEST_RUN_ID", "local-" + datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%d-%H%M%S"))
RPS_PER_USER = _number("RPS_PER_USER", 1.0)
ENGINE_INSTANCES = max(1, int(_number("ENGINE_INSTANCES", 1)))
THROTTLE_STOP_SECONDS = int(_number("THROTTLE_STOP_SECONDS", 60))

if RPS_PER_USER <= 0:
    sys.exit("RPS_PER_USER must be above 0.")


def _parse_scenarios(text: str) -> dict[str, int]:
    scenarios: dict[str, int] = {}

    for part in (item.strip() for item in text.split(",")):
        if not part:
            continue

        name, _, weight = part.partition(":")
        name = name.strip().upper()

        if name not in ("S1", "S2", "S3", "S4"):
            sys.exit(f"SCENARIOS names S1, S2, S3 and S4, not '{name}'.")

        try:
            scenarios[name] = int(weight) if weight else 1
        except ValueError:
            sys.exit(f"The weight of {name} in SCENARIOS must be a whole number, not '{weight}'.")

    if not scenarios:
        sys.exit("SCENARIOS names no scenario.")

    return scenarios


SCENARIOS = _parse_scenarios(_setting("SCENARIOS", "S1,S2,S3,S4"))


class _ApiUser(HttpUser):
    """A user of one scenario: one request a task, at most RPS_PER_USER tasks a second."""

    abstract = True
    scenario = ""
    key_variable = ""
    wait_time = constant_throughput(RPS_PER_USER)

    def on_start(self) -> None:
        self.client.headers["X-Load-Test"] = RUN_ID
        self.client.headers["User-Agent"] = f"2s-load-test/{RUN_ID}"
        self.client.headers["Accept"] = "application/json"

        if self.key_variable:
            self.client.headers["Authorization"] = "ApiKey " + os.environ[self.key_variable].strip()

    def _get(self, path: str, name: str) -> None:
        with self.client.get(path, name=name, catch_response=True) as response:
            _judge(response)

    def _read_annotation(self) -> None:
        self._get(f"{VIEW_PATH}/annotations/{quote(random.choice(ANNOTATION_KEYS))}", "S3_annotation_get")

    def _list_annotations(self) -> None:
        self._get(f"{VIEW_PATH}/annotations", "S3_annotation_list")

    def _read_descendants(self) -> None:
        self._get(f"{VIEW_PATH}/annotations/{quote(random.choice(DESCENDANT_KEYS))}/all", "S3_descendants")


def _judge(response) -> None:
    """Only a 200 is a success: a 401 or 403 of a wrong key must fail the run, not look fast."""
    if response.status_code == 200:
        response.success()
        return

    # the error code of the API's ErrorResponse, or the first bytes of whatever came back; never a header
    detail = (response.text or "")[:200].replace("\n", " ")
    response.failure(f"HTTP {response.status_code}: {detail}")


class DiscoveryUser(_ApiUser):
    """S1: the discovery document, anonymous: Flex and the network only, no Cosmos DB."""

    scenario = "S1"

    @task
    def auth_configuration(self) -> None:
        self._get("/v1/auth/configuration", "S1_auth_configuration")


class ConfigurationReadUser(_ApiUser):
    """S2: the resolved configuration of a random key, as a machine reads its configuration."""

    scenario = "S2"
    key_variable = "LOADTEST_READER_KEY"

    @task
    def resolved_configuration(self) -> None:
        key = quote(random.choice(RESOLVED_KEYS))
        self._get(f"{VIEW_PATH}/configuration/{key}/resolved", "S2_configuration_resolved")


class AnnotationReadUser(_ApiUser):
    """S3: the reads of the admin UI and the SDKs."""

    scenario = "S3"
    key_variable = "LOADTEST_READER_KEY"

    @task(70)
    def read_annotation(self) -> None:
        self._read_annotation()

    @task(20)
    def list_annotations(self) -> None:
        self._list_annotations()

    @task(10)
    def read_descendants(self) -> None:
        self._read_descendants()


_WRITE_COUNTER = itertools.count(1)


class MixedWriteUser(_ApiUser):
    """S4: the reads of S3 (90 %) and writes (10 %) of the write targets, as the writer machine."""

    scenario = "S4"
    key_variable = "LOADTEST_WRITER_KEY"

    @task(63)
    def read_annotation(self) -> None:
        self._read_annotation()

    @task(18)
    def list_annotations(self) -> None:
        self._list_annotations()

    @task(9)
    def read_descendants(self) -> None:
        self._read_descendants()

    @task(10)
    def write_annotation(self) -> None:
        key = random.choice(WRITE_KEYS)
        name = key.split(".", 1)[1]
        counter = next(_WRITE_COUNTER)
        body = {
            # the members the runtime type requires; the route sets the key, project and view again
            "AnnotationKey": key,
            "Name": name,
            "AnnotationType": "Responsibility",
            "ProjectName": PROJECT,
            "ViewName": VIEW,
            "Title": f"Write target {name.rsplit('-', 1)[-1]}",
            "Description": "Written by the S4 scenario of the load test (PUT); its Values change on every write.",
            "Labels": ["load-test", "write-target"],
            "Values": {
                "run": RUN_ID,
                "counter": counter,
                "at": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"),
            },
        }

        with self.client.put(
            f"{VIEW_PATH}/annotations/{quote(key)}", json=body, name="S4_annotation_put", catch_response=True
        ) as response:
            _judge(response)


USER_CLASSES = (DiscoveryUser, ConfigurationReadUser, AnnotationReadUser, MixedWriteUser)

# Locust runs every non-abstract HttpUser of this module: the scenarios not chosen become abstract.
for _user_class in USER_CLASSES:
    _user_class.abstract = _user_class.scenario not in SCENARIOS
    _user_class.weight = SCENARIOS.get(_user_class.scenario, 1)

# Locust collects every User class of the module's globals: the loop variable would be a second MixedWriteUser
del _user_class

_missing = sorted(
    {
        user_class.key_variable
        for user_class in USER_CLASSES
        if not user_class.abstract and user_class.key_variable and not _setting(user_class.key_variable)
    }
)

if _missing:
    sys.exit(f"Missing {', '.join(_missing)} for the scenarios {', '.join(SCENARIOS)} (README.md, 'Local dry run').")


if _setting("LOAD_PROFILE").lower() == "step":

    def _stages() -> list[float]:
        try:
            stages = [float(item) for item in _setting("STEP_STAGES", "10,25,50,100").split(",") if item.strip()]
        except ValueError:
            sys.exit("STEP_STAGES must be numbers separated by commas, e.g. 10,25,50,100.")

        if not stages or any(stage <= 0 for stage in stages):
            sys.exit("STEP_STAGES needs at least one stage above 0.")

        return stages

    STEP_STAGES = _stages()
    STEP_SECONDS = _number("STEP_SECONDS", 300)
    STEP_SPAWN_RATE = _number("STEP_SPAWN_RATE", 10)

    class StepShape(LoadTestShape):
        """The step profile: each stage of STEP_STAGES requests a second for STEP_SECONDS, then the test stops.

        Azure Load Testing spreads the users over its engines, so keep ENGINE_INSTANCES at 1 there.
        """

        def tick(self):
            stage = int(self.get_run_time() // STEP_SECONDS)

            if stage >= len(STEP_STAGES):
                return None

            users = max(1, round(STEP_STAGES[stage] / RPS_PER_USER / ENGINE_INSTANCES))
            return users, STEP_SPAWN_RATE


class ThrottleGuard:
    """Stops the run once 90 % of the seconds of the last THROTTLE_STOP_SECONDS had a 429 or a 503: "a minute of 429s".

    A Flex Consumption app answers 429 when no instance is free; the API answers 503 with Retry-After when it sheds
    load. Throttling of Cosmos DB that outlasts the SDK's retries comes back as a 500 and counts as an error for
    autoStop instead; its 429s are in the Cosmos DB metrics of the report.
    """

    SHARE = 0.9

    def __init__(self, window: int, clock=time.monotonic) -> None:
        self.window = window
        self.clock = clock
        self.seconds: collections.deque[int] = collections.deque()
        self.tripped = False

    def record(self, status: int) -> bool:
        """Records an answer; True once (the first time the window is throttled)."""
        if self.window <= 0 or self.tripped or status not in THROTTLING_STATUSES:
            return False

        now = int(self.clock())

        if not self.seconds or self.seconds[-1] != now:
            self.seconds.append(now)

        while self.seconds and self.seconds[0] <= now - self.window:
            self.seconds.popleft()

        # the deque holds the distinct throttled seconds of the window, at most `window` of them
        if len(self.seconds) >= self.SHARE * self.window:
            self.tripped = True

        return self.tripped


_GUARD = ThrottleGuard(THROTTLE_STOP_SECONDS)
_ENVIRONMENT: list = [None]


@events.request.add_listener
def _on_request(response=None, **_ignored) -> None:
    status = getattr(response, "status_code", None)

    if status is None or not _GUARD.record(status):
        return

    LOGGER.error(
        "Throttled (429 or 503) in %d %% of the seconds of the last %s: stopping the run %s.",
        ThrottleGuard.SHARE * 100,
        THROTTLE_STOP_SECONDS,
        RUN_ID,
    )
    environment = _ENVIRONMENT[0]

    if environment is not None and environment.runner is not None:
        environment.process_exit_code = 3
        # not from this user's greenlet, which the quit kills
        gevent.spawn(environment.runner.quit)


@events.init.add_listener
def _on_init(environment, **_ignored) -> None:
    _ENVIRONMENT[0] = environment
    chosen = ", ".join(f"{name}x{weight}" for name, weight in SCENARIOS.items())
    profile = _setting("LOAD_PROFILE") or "users"
    LOGGER.info(
        "Load test run %s against %s, target %s.%s/%s, scenarios %s, %s request(s) a second per user, profile %s.",
        RUN_ID,
        environment.host or "(no host)",
        ORGANIZATION,
        PROJECT,
        VIEW,
        chosen,
        RPS_PER_USER,
        profile,
    )

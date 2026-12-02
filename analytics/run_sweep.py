"""Feeds the mock trace to the backend once per configuration with Monitoring.Agent mock-feed.

For every seed and flush interval: Gorilla without a filter, then Swing and Deadband at every epsilon level.
Each mock-feed call creates and enrolls its own two hosts through the development host endpoint,
<run>-raw (baseline level 2) and <run>-<filter>, where <run> is common.run_name. A row per run goes to
analytics/results/runs.csv, which report.py joins to the database by host name.

Epsilon is given as a percent of the value range of each metric in the seed's trace and converted to the
float32 value the envelope carries. The real agent cannot do this: it does not know the range in advance.

The backend must run in Development (open POST /api/hosts) at --server, with the enrollment rate limit raised
(Enrollment__RateLimitPerMinute=1000), because every run enrolls two hosts. A failed run leaves a half-created
host pair behind, so start a new sweep after a failure. No database access is needed here.
"""

from __future__ import annotations

import argparse
import csv
import datetime as dt
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path

import numpy as np
import pandas as pd

from common import AGENT_PROJECT, LOSSY_FILTERS, REPO_ROOT, RESULTS_DIR, RUNS_FILE, TRACES_DIR, agent_dll, load_trace, run_name

AGENT_DLL = agent_dll()

# mock-feed option per metric kind. Both network directions share one epsilon.
EPSILON_OPTIONS = {"cpu.usage": "--epsilon-cpu", "mem.used": "--epsilon-mem", "disk.used": "--epsilon-disk", "net": "--epsilon-net"}

MANIFEST_COLUMNS = [
    "sweep_id", "run_name", "filter", "epsilon_percent", "flush_seconds", "seed", "duration_seconds", "start",
    "trace_file", "epsilon_cpu", "epsilon_mem", "epsilon_disk", "epsilon_net",
]


@dataclass(frozen=True)
class Run:
    filter: str
    epsilon_percent: float
    flush_seconds: int
    seed: int


def plan(seeds: list[int], flushes: list[int], percents: list[float], filters: list[str] | None = None) -> list[Run]:
    """Gorilla first for every seed, so the trace exists before an epsilon has to be derived from it.
    Without Gorilla in the filters, main() exports the trace before the first run."""
    filters = filters or ["gorilla", *LOSSY_FILTERS]
    runs = []
    for seed in seeds:
        for flush in flushes:
            if "gorilla" in filters:
                runs.append(Run("gorilla", 0.0, flush, seed))
            runs.extend(Run(name, percent, flush, seed) for name in LOSSY_FILTERS if name in filters for percent in percents)
    return runs


def trace_file(seed: int, start: int, duration: int, profile: str = "mixed", traces_dir: Path | None = None) -> str:
    """Trace path as mock-feed names it: relative to analytics/results for the default directory, absolute otherwise.
    The mixed profile keeps its original name."""
    name = f"mock-seed{seed}-start{start}-{duration}s.csv" if profile == "mixed" else f"mock-{profile}-seed{seed}-start{start}-{duration}s.csv"
    if traces_dir is None or traces_dir.resolve() == TRACES_DIR.resolve():
        return f"traces/{name}"
    return str((traces_dir / name).resolve())


def epsilons(trace: pd.DataFrame, percent: float) -> dict[str, float]:
    """Epsilon per mock-feed option: percent of the trace range, rounded to float32 like the envelope.
    The network option takes the smaller range of net.rx and net.tx, so neither series gets a looser bound."""
    ranges = trace.groupby("metric")["value"].agg(lambda v: v.max() - v.min())
    ranges["net"] = min(ranges["net.rx"], ranges["net.tx"])
    return {key: float(np.float32(percent / 100 * ranges[key])) for key in EPSILON_OPTIONS}


def feed_command(run: Run, name: str, arguments: argparse.Namespace, epsilon: dict[str, float] | None) -> list[str]:
    command = [
        "dotnet", str(AGENT_DLL), "mock-feed",
        "--server", arguments.server,
        "--name", name,
        "--seed", str(run.seed),
        "--flush", str(run.flush_seconds),
        "--duration", str(arguments.duration),
        "--start", str(arguments.start),
        "--out", str(getattr(arguments, "traces_dir", TRACES_DIR)),
        "--filter", run.filter,
        "--profile", getattr(arguments, "profile", "mixed"),
    ]
    for key, value in (epsilon or {}).items():
        # Nine significant digits round-trip a float32 exactly.
        command += [EPSILON_OPTIONS[key], format(value, ".9g")]
    return command


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--server", default="http://localhost:5103")
    parser.add_argument("--seeds", type=int, nargs="+", default=[42, 43, 44])
    parser.add_argument("--flush", type=int, nargs="+", default=[10, 20, 30])
    parser.add_argument("--percents", type=float, nargs="+", default=[0.1, 0.5, 1, 2, 5],
                        help="epsilon levels, percent of the range of each trace")
    parser.add_argument("--duration", type=int, default=3600, help="trace length in seconds")
    parser.add_argument("--start", type=int, default=1760000000, help="first timestamp of every trace")
    parser.add_argument("--profile", choices=["mixed", "idle", "load"], default="mixed", help="mock load profile")
    parser.add_argument("--filters", nargs="+", choices=["gorilla", *LOSSY_FILTERS], default=["gorilla", *LOSSY_FILTERS])
    parser.add_argument("--traces-dir", type=Path, default=TRACES_DIR, help="where mock-feed writes the trace")
    parser.add_argument("--sweep-id", default=dt.datetime.now(dt.timezone.utc).strftime("%Y%m%dT%H%M%S"))
    parser.add_argument("--skip-build", action="store_true", help="use the agent build that already exists")
    parser.add_argument("--dry-run", action="store_true", help="list the configurations and exit")
    arguments = parser.parse_args()
    if not arguments.sweep_id.isalnum():
        parser.error("the sweep ID must be letters and digits only")

    runs = plan(arguments.seeds, arguments.flush, arguments.percents, arguments.filters)
    if arguments.dry_run:
        print("\n".join(run_name(arguments.sweep_id, r.filter, r.epsilon_percent, r.flush_seconds, r.seed) for r in runs))
        print(f"{len(runs)} configurations, sweep {arguments.sweep_id}")
        return 0

    if not arguments.skip_build:
        subprocess.run(["dotnet", "build", str(AGENT_PROJECT), "-nologo", "-v", "q"], check=True, cwd=REPO_ROOT)

    if "gorilla" not in arguments.filters:
        for seed in arguments.seeds:
            path = Path(trace_file(seed, arguments.start, arguments.duration, arguments.profile, arguments.traces_dir))
            if not (path if path.is_absolute() else RESULTS_DIR / path).exists():
                subprocess.run(["dotnet", str(AGENT_DLL), "mock-feed", "--export-only", "true", "--seed", str(seed),
                                "--duration", str(arguments.duration), "--start", str(arguments.start),
                                "--profile", arguments.profile, "--out", str(arguments.traces_dir)], check=True, cwd=REPO_ROOT)

    RESULTS_DIR.mkdir(parents=True, exist_ok=True)
    new_manifest = not RUNS_FILE.exists()
    with RUNS_FILE.open("a", newline="", encoding="utf-8") as manifest:
        writer = csv.DictWriter(manifest, fieldnames=MANIFEST_COLUMNS)
        if new_manifest:
            writer.writeheader()
        for index, run in enumerate(runs, start=1):
            name = run_name(arguments.sweep_id, run.filter, run.epsilon_percent, run.flush_seconds, run.seed)
            path = trace_file(run.seed, arguments.start, arguments.duration, arguments.profile, arguments.traces_dir)
            epsilon = epsilons(load_trace(path), run.epsilon_percent) if run.filter in LOSSY_FILTERS else None
            result = subprocess.run(feed_command(run, name, arguments, epsilon), cwd=REPO_ROOT, capture_output=True, text=True)
            if result.returncode != 0:
                print(result.stdout, result.stderr, sep="\n", file=sys.stderr)
                print(f"mock-feed failed for {name}. Is the backend running in Development at {arguments.server}?", file=sys.stderr)
                if "http_429" in result.stderr:
                    print("Every run enrolls two hosts. Start the backend with Enrollment__RateLimitPerMinute=1000.", file=sys.stderr)
                return 1
            epsilon = epsilon or {key: 0.0 for key in EPSILON_OPTIONS}
            writer.writerow({
                "sweep_id": arguments.sweep_id, "run_name": name, "filter": run.filter,
                "epsilon_percent": run.epsilon_percent, "flush_seconds": run.flush_seconds, "seed": run.seed,
                "duration_seconds": arguments.duration, "start": arguments.start, "trace_file": path,
                "epsilon_cpu": epsilon["cpu.usage"], "epsilon_mem": epsilon["mem.used"],
                "epsilon_disk": epsilon["disk.used"], "epsilon_net": epsilon["net"],
            })
            manifest.flush()
            print(f"[{index}/{len(runs)}] {name}: {result.stdout.strip().splitlines()[-1]}")

    print(f"Sweep {arguments.sweep_id} is complete: {len(runs)} runs, manifest {RUNS_FILE}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

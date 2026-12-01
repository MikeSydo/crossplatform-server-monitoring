"""Dataset sweep without a backend (decision A39).

For every profile (idle, load, mixed) and seed:
1. mock-feed --export-only writes the deterministic 1 Hz trace to analytics/datasets/mock-<profile>-seed<seed>/
   with a manifest.json (parameters, point count, size, SHA-256). Large trace files are gitignored; the
   manifests are committed, so anyone can regenerate the same data and check it.
2. Monitoring.Agent replay runs the trace through raw (level 2), Gorilla (level 3), Swing, and Deadband at
   every epsilon level and flush interval, with the agent's and the backend's own code, and writes
   analytics/results/traffic/<sweep>/replay-<profile>-seed<seed>.csv.

dataset_report.py turns a sweep into tables, plots, and Results log rows. A 30-day trace has about 13 million
points per profile; generation and replay take a few minutes each.
"""

from __future__ import annotations

import argparse
import datetime as dt
import hashlib
import json
import subprocess
import sys
from pathlib import Path

from common import AGENT_PROJECT, DATASETS_DIR, TRAFFIC_DIR, REPO_ROOT, agent_dll

PROFILES = ["idle", "load", "mixed"]
DAY = 86_400


def dataset_dir(profile: str, seed: int, datasets_dir: Path = DATASETS_DIR) -> Path:
    return datasets_dir / f"mock-{profile}-seed{seed}"


def trace_name(profile: str, seed: int, start: int, duration: int) -> str:
    """As mock-feed names it. The mixed profile keeps its original name."""
    prefix = "mock" if profile == "mixed" else f"mock-{profile}"
    return f"{prefix}-seed{seed}-start{start}-{duration}s.csv"


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def manifest(profile: str, seed: int, start: int, duration: int, trace: Path) -> dict:
    with open(trace, "rb") as handle:
        points = sum(1 for _ in handle) - 1
    return {
        "generator": "Monitoring.Agent mock-feed --export-only true",
        "profile": profile,
        "seed": seed,
        "start": start,
        "duration_seconds": duration,
        "file": trace.name,
        "format": "metric,timestamp,value (metric 1 cpu.usage, 2 mem.used, 3 disk.used, 4 net.rx, 5 net.tx)",
        "points": points,
        "bytes": trace.stat().st_size,
        "sha256": sha256(trace),
        "command": (f"dotnet src/Monitoring.Agent/bin/Debug/net10.0/Monitoring.Agent.dll mock-feed --export-only true "
                    f"--profile {profile} --seed {seed} --start {start} --duration {duration} "
                    f"--out analytics/datasets/{dataset_dir(profile, seed).name}"),
    }


def generate(dll: Path, profile: str, seed: int, start: int, duration: int, datasets_dir: Path) -> Path:
    directory = dataset_dir(profile, seed, datasets_dir)
    trace = directory / trace_name(profile, seed, start, duration)
    manifest_file = directory / "manifest.json"
    if trace.exists() and manifest_file.exists():
        expected = json.loads(manifest_file.read_text(encoding="utf-8"))
        if expected.get("file") == trace.name and expected.get("sha256") == sha256(trace):
            print(f"{trace.name}: present, checksum matches the manifest")
            return trace

    subprocess.run(["dotnet", str(dll), "mock-feed", "--export-only", "true", "--profile", profile, "--seed", str(seed),
                    "--start", str(start), "--duration", str(duration), "--out", str(directory)], check=True, cwd=REPO_ROOT)
    data = manifest(profile, seed, start, duration, trace)
    if manifest_file.exists():
        previous = json.loads(manifest_file.read_text(encoding="utf-8"))
        if previous.get("file") == trace.name and previous.get("sha256") != data["sha256"]:
            raise RuntimeError(f"{trace.name} does not match its committed manifest: the generator changed.")
    manifest_file.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    return trace


def replay_command(dll: Path, trace: Path, out: Path, filters: list[str], flushes: list[int], percents: list[float],
                   start: int | None = None, absolute: dict[str, float] | None = None) -> list[str]:
    command = ["dotnet", str(dll), "replay", "--trace", str(trace), "--out", str(out),
               "--filters", ",".join(filters), "--flush", ",".join(map(str, flushes))]
    if percents:
        command += ["--epsilon-percents", ",".join(f"{p:g}" for p in percents)]
    if start is not None:
        command += ["--start", str(start)]
    for key, value in (absolute or {}).items():
        command += [f"--epsilon-{key}", format(value, ".9g")]
    return command


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--profiles", nargs="+", choices=PROFILES, default=PROFILES)
    parser.add_argument("--seeds", type=int, nargs="+", default=[42])
    parser.add_argument("--days", type=float, default=30, help="trace length in days")
    parser.add_argument("--start", type=int, default=1760000000)
    parser.add_argument("--filters", nargs="+", default=["raw", "gorilla", "swing", "deadband"])
    parser.add_argument("--flush", type=int, nargs="+", default=[10, 20, 30])
    parser.add_argument("--percents", type=float, nargs="+", default=[0.1, 0.5, 1, 2, 5])
    parser.add_argument("--datasets-dir", type=Path, default=DATASETS_DIR)
    parser.add_argument("--sweep-id", default=dt.datetime.now(dt.timezone.utc).strftime("%Y%m%dT%H%M%S"))
    parser.add_argument("--configuration", default="Debug", help="agent build configuration")
    parser.add_argument("--skip-build", action="store_true")
    arguments = parser.parse_args()
    if not arguments.sweep_id.isalnum():
        parser.error("the sweep ID must be letters and digits only")

    duration = int(arguments.days * DAY)
    dll = agent_dll(arguments.configuration)
    if not arguments.skip_build:
        subprocess.run(["dotnet", "build", str(AGENT_PROJECT), "-c", arguments.configuration, "-nologo", "-v", "q"],
                       check=True, cwd=REPO_ROOT)

    out_dir = TRAFFIC_DIR / arguments.sweep_id
    out_dir.mkdir(parents=True, exist_ok=True)
    started = dt.datetime.now()
    for profile in arguments.profiles:
        for seed in arguments.seeds:
            trace = generate(dll, profile, seed, arguments.start, duration, arguments.datasets_dir)
            out = out_dir / f"replay-{profile}-seed{seed}.csv"
            subprocess.run(replay_command(dll, trace, out, arguments.filters, arguments.flush, arguments.percents,
                                          start=arguments.start), check=True, cwd=REPO_ROOT)
    (out_dir / "sweep.json").write_text(json.dumps({
        "sweep_id": arguments.sweep_id, "profiles": arguments.profiles, "seeds": arguments.seeds,
        "duration_seconds": duration, "start": arguments.start, "filters": arguments.filters,
        "flush": arguments.flush, "percents": arguments.percents,
    }, indent=2) + "\n", encoding="utf-8")
    print(f"Sweep {arguments.sweep_id} is complete in {dt.datetime.now() - started}: {out_dir}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

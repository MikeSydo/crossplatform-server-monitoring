"""Report of a dataset sweep (replay_sweep.py): X next to Y per load profile, tables, plots, rows for Result_Log.md.

Writes analytics/results/traffic/<sweep>/report/:
  levels.csv        bytes per day of one host for levels 1 to 4 and X against level 2 (reference configuration)
  metrics.csv       X and Y per metric at the reference configuration
  tradeoff.csv      every epsilon level at the reference flush interval
  flush.csv         X of the whole body per flush interval
  fleet.csv         the levels for a fleet of identical hosts (illustration)
  violations.csv    configurations whose error exceeds epsilon or whose reconstruction misses a point: must be empty
  db_check.csv      with --db-sweep: replayed bytes and counters against what the backend stored for the same runs
  results_log.md    rows for the dataset table of Result_Log.md
  *.png             levels, tradeoff per profile, flush

With --db-sweep, the sweep of run_sweep.py with that ID (for example the idle trace fed through the backend)
is read from the database (ANALYTICS_DB_URL) with SQL aggregates only, and every run is compared with the replay of
the same trace, filter, epsilon, and flush interval. The bytes must be identical.
"""

from __future__ import annotations

import argparse
import datetime as dt
import re
import sys
from pathlib import Path

import pandas as pd

import traffic
import traffic_plots
from common import TRAFFIC_DIR, create_db_engine, load_runs, read_sql_file, sweep_prefix

FILE_PATTERN = re.compile(r"replay-(?P<profile>[a-z]+)-seed(?P<seed>\d+)\.csv$")
GROUP = ["profile"]


def latest_sweep() -> str:
    """The sweep whose replay finished last."""
    sweeps = [p for p in TRAFFIC_DIR.iterdir() if (p / "sweep.json").exists()] if TRAFFIC_DIR.exists() else []
    if not sweeps:
        raise FileNotFoundError(f"No sweep in {TRAFFIC_DIR}. Run analytics/replay_sweep.py first.")
    return max(sweeps, key=lambda p: (p / "sweep.json").stat().st_mtime).name


def load_sweep(directory: Path) -> pd.DataFrame:
    frames = []
    for path in sorted(directory.glob("replay-*.csv")):
        match = FILE_PATTERN.search(path.name)
        if match:
            frames.append(pd.read_csv(path).assign(profile=match["profile"], seed=int(match["seed"])))
    if not frames:
        raise FileNotFoundError(f"No replay-*.csv in {directory}.")
    return pd.concat(frames, ignore_index=True)


def db_check(replay: pd.DataFrame, sweep_id: str) -> pd.DataFrame:
    """Each run of a run_sweep.py sweep against the replay of the same trace and configuration."""
    runs = load_runs(sweep_id)
    engine = create_db_engine()
    bodies = read_sql_file(engine, "x_full_body_by_run.sql", sweep_prefix=sweep_prefix(sweep_id))
    series = read_sql_file(engine, "x_by_metric.sql", sweep_prefix=sweep_prefix(sweep_id))
    replay = traffic.prepare(replay)
    rows = []
    for run in runs.itertuples():
        trace = Path(run.trace_file).name.removesuffix(".csv")
        setting = traffic.setting_label(run.filter, run.epsilon_percent)
        match = replay[(replay["trace"] == trace) & (replay["flush_seconds"] == run.flush_seconds)]
        optimized = match[(match["filter"] == run.filter) & (match["setting"] == setting)]
        raw = match[match["filter"] == "raw"]
        body = bodies[bodies["run_name"] == run.run_name]
        knots = series[series["run_name"] == run.run_name]["knots"].sum()
        if optimized.empty or raw.empty or body.empty:
            rows.append({"run_name": run.run_name, "trace": trace, "checked": False})
            continue
        rows.append({
            "run_name": run.run_name, "trace": trace, "filter": run.filter, "setting": setting,
            "flush_seconds": run.flush_seconds, "checked": True,
            "db_payload_bytes": int(body["payload_bytes"].iloc[0]), "replay_body_bytes": int(optimized["body_bytes"].iloc[0]),
            "db_raw_payload_bytes": int(body["raw_payload_bytes"].iloc[0]), "replay_raw_body_bytes": int(raw["body_bytes"].iloc[0]),
            "db_knots": int(knots), "replay_knots": int(optimized["knots"].sum()),
        })
    check = pd.DataFrame(rows)
    if "db_payload_bytes" in check:
        check["equal"] = ((check["db_payload_bytes"] == check["replay_body_bytes"])
                          & (check["db_raw_payload_bytes"] == check["replay_raw_body_bytes"])
                          & (check["db_knots"] == check["replay_knots"]))
    return check


def build(replay: pd.DataFrame, out: Path, flush: int, setting: str, hosts: int, date: str) -> dict[str, pd.DataFrame]:
    series, configs = traffic.summarize(replay, GROUP)
    levels = traffic.levels_table(configs, GROUP, flush, setting)
    tables = {
        "levels": levels,
        "metrics": traffic.metric_table(series, flush, setting),
        "tradeoff": traffic.tradeoff_table(series, flush),
        "flush": traffic.flush_table(configs, setting),
        "fleet": traffic.fleet_table(levels, GROUP, hosts),
        "violations": traffic.violations(series),
        "series_all": series,
        "configs_all": configs,
    }
    out.mkdir(parents=True, exist_ok=True)
    for name, table in tables.items():
        table.to_csv(out / f"{name}.csv", index=False)

    # Bytes are reported per host and day; the trace length only averages them, so it stays out of the label.
    seeds = replay.groupby("profile")["seed"].unique()
    labels = {(p,): f"mock {p}, seed {', '.join(map(str, sorted(seeds[p])))}, flush {flush} s" for p in seeds.index}
    (out / "results_log.md").write_text(
        traffic.results_log_markdown(series, configs, GROUP, labels, flush, setting, date, "dataset"), encoding="utf-8")

    traffic_plots.save(traffic_plots.plot_levels(levels, GROUP, traffic_plots.title("levels", "dataset", flush=flush, setting=setting)),
                      out, "levels")
    for profile in sorted(replay["profile"].unique()):
        tradeoff = tables["tradeoff"][tables["tradeoff"]["profile"] == profile]
        gorilla = series[(series["profile"] == profile) & (series["filter"] == "gorilla") & (series["flush_seconds"] == flush)]
        traffic_plots.save(traffic_plots.plot_tradeoff(tradeoff, gorilla, traffic_plots.title("tradeoff", "dataset", group=profile, flush=flush)),
                          out, f"tradeoff-{profile}")
    traffic_plots.save(traffic_plots.plot_flush(tables["flush"], GROUP, traffic_plots.title("flush", "dataset", setting=setting)), out, "flush")
    return tables


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--sweep-id", help="replay_sweep.py sweep (default: the most recent)")
    parser.add_argument("--flush", type=int, default=30, help="reference flush interval")
    parser.add_argument("--setting", default="1%", help="reference epsilon level of the lossy filters, for example 1%%")
    parser.add_argument("--hosts", type=int, default=1000, help="fleet size of the illustration table")
    parser.add_argument("--lang", default="en", choices=sorted(traffic_plots.TEXT), help="language of the figure labels")
    parser.add_argument("--db-sweep", help="run_sweep.py sweep ID to check against the database (needs ANALYTICS_DB_URL)")
    arguments = parser.parse_args()
    traffic_plots.set_language(arguments.lang)

    sweep = arguments.sweep_id or latest_sweep()
    directory = TRAFFIC_DIR / sweep
    replay = load_sweep(directory)
    out = directory / "report"
    tables = build(replay, out, arguments.flush, arguments.setting, arguments.hosts, dt.date.today().isoformat())

    status = 0
    if not tables["violations"].empty:
        print(f"{len(tables['violations'])} series exceed epsilon or miss points: see {out / 'violations.csv'}", file=sys.stderr)
        status = 1
    if arguments.db_sweep:
        check = db_check(replay, arguments.db_sweep)
        check.to_csv(out / "db_check.csv", index=False)
        checked = check[check["checked"]]
        print(f"Database check of sweep {arguments.db_sweep}: {int(checked['equal'].sum()) if 'equal' in checked else 0} of "
              f"{len(checked)} runs identical to the replay, {len(check) - len(checked)} without a matching replay")
        if checked.empty or not checked["equal"].all():
            status = 1

    print(tables["levels"].to_string(index=False, float_format=lambda v: f"{v:,.1f}"))
    print(f"Report of sweep {sweep}: {out}")
    return status


if __name__ == "__main__":
    sys.exit(main())

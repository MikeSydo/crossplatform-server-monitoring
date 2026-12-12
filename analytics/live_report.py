"""Report of the live run on real runners: the artifacts of .github/workflows/live.yml.

Each segment directory (live-<os>-seg<N>/) holds segment.csv, activities.csv, and for each agent (raw and swing,
side by side on the same host): <variant>-trace.csv (its own 1 Hz trace), <variant>-batches.csv (every batch
with payload_bytes), <variant>-batch_series.csv, <variant>-samples.csv, and <variant>-epsilons.csv.

Two views, both per OS and load profile, added up over the segments:
  measured  what the two agents really sent: payload_bytes per day of the raw agent (level 2) and the swing
            agent (level 4), X between them, and Y of the swing agent's stored samples against its trace;
  replayed  the swing agent's trace replayed offline through levels 2 to 4 (and level 1 by estimate), at the
            percent grid and at the live epsilons ('abs'), so every level is compared on the same signal. The
            reference is 1 % of each series' range (--setting), the definition the dataset uses, so both sources
            report X at the same error bound. The live epsilons of the agents (1 pp for percent metrics) are a
            different, absolute bound; their measured X confirms the replay on real traffic.

Writes <out>/ with the same tables and figures as dataset_report.py plus measured.csv, measured_y.csv, and
copies the traces as gzip to <out>/datasets/live/<os>-<variant>/ for analytics/datasets/live.
"""

from __future__ import annotations

import argparse
import bisect
import datetime as dt
import gzip
import shutil
import subprocess
import sys
from pathlib import Path

import numpy as np
import pandas as pd

import traffic
import traffic_plots
from common import METRIC_CODES, REPO_ROOT, agent_dll
from metrics import error_metrics
from replay_sweep import replay_command

GROUP = ["os", "profile"]
# Samples at most this far apart belong to one run: the second between them is a missed tick, not a gap.
MISSED_TICK_SECONDS = 2
NET_KINDS = (4, 5)


def segments(artifacts: Path) -> list[Path]:
    found = sorted({path.parent for path in artifacts.rglob("segment.csv")})
    if not found:
        raise FileNotFoundError(f"No segment.csv under {artifacts}.")
    return found


def segment_info(directory: Path) -> dict:
    row = pd.read_csv(directory / "segment.csv").iloc[0]
    return {"os": str(row["os"]), "segment": int(row["segment"]), "profile": str(row["profile"]), "flush": int(row["flush"])}


def read_trace(path: Path) -> pd.DataFrame:
    trace = pd.read_csv(path)
    trace["metric"] = trace["metric"].astype(int)
    return trace[np.isfinite(trace["value"])]


def trace_span(trace: pd.DataFrame) -> int:
    return int(trace["timestamp"].max() - trace["timestamp"].min() + 1) if len(trace) else 0


def measured_segment(directory: Path, info: dict) -> tuple[dict, list[dict]]:
    """Bytes of both agents and the error of the swing agent's stored samples for one segment."""
    row = dict(info)
    for variant in ("raw", "swing"):
        batches = pd.read_csv(directory / f"{variant}-batches.csv")
        data = batches[batches["series_count"] > 0]
        row[f"{variant}_seconds"] = trace_span(read_trace(directory / f"{variant}-trace.csv"))
        row[f"{variant}_batches"] = len(data)
        row[f"{variant}_payload_bytes"] = int(data["payload_bytes"].sum())
        row[f"{variant}_heartbeat_bytes"] = int(batches.loc[batches["series_count"] == 0, "payload_bytes"].sum())

    trace = read_trace(directory / "swing-trace.csv")
    samples = pd.read_csv(directory / "swing-samples.csv")
    epsilons = pd.read_csv(directory / "swing-epsilons.csv").set_index("metric")["epsilon"]
    errors = []
    for metric, original in trace.groupby("metric"):
        stored = samples[samples["metric"] == metric]
        if stored.empty:
            continue
        # Samples after the last stored point belong to the open segment that was never sent.
        covered = original[original["timestamp"] <= stored["timestamp"].max()]
        result = error_metrics(covered, stored)
        result["extra"], result["filled"] = split_unmatched(covered["timestamp"], stored["timestamp"])
        errors.append({**info, "metric": METRIC_CODES[metric], "epsilon": float(epsilons.get(metric, np.nan)), **result})
    return row, errors


def split_unmatched(trace_times: pd.Series, stored_times: pd.Series) -> tuple[int, int]:
    """Stored seconds without a trace sample: filled when they lie inside a missed tick (the backend reconstructs
    that second between the knots around it, as designed), extra otherwise. Returns (extra, filled)."""
    times = sorted(int(t) for t in trace_times)
    present = set(times)
    extra = filled = 0
    for timestamp in (int(t) for t in stored_times if int(t) not in present):
        index = bisect.bisect_left(times, timestamp)
        if 0 < index < len(times) and times[index] - times[index - 1] <= MISSED_TICK_SECONDS:
            filled += 1
        else:
            extra += 1
    return extra, filled


def live_epsilons(directory: Path) -> dict[str, float] | None:
    """Epsilons the swing agent used, as replay options. The network bound is the same for rx and tx."""
    epsilons = pd.read_csv(directory / "swing-epsilons.csv").set_index("metric")["epsilon"]
    if not {1, 2, 3}.issubset(epsilons.index) or not any(k in epsilons.index for k in NET_KINDS):
        return None
    net = max(float(epsilons[k]) for k in NET_KINDS if k in epsilons.index)
    return {"cpu": float(epsilons[1]), "mem": float(epsilons[2]), "disk": float(epsilons[3]), "net": net}


def replay_segment(dll: Path, directory: Path, info: dict, out: Path, percents: list[float]) -> pd.DataFrame:
    target = out / "replay" / f"replay-{info['os']}-seg{info['segment']}.csv"
    target.parent.mkdir(parents=True, exist_ok=True)
    command = replay_command(dll, directory / "swing-trace.csv", target, ["raw", "gorilla", "swing", "deadband"],
                             [10, 20, 30], percents, absolute=live_epsilons(directory))
    subprocess.run(command, check=True, cwd=REPO_ROOT)
    replay = pd.read_csv(target)
    replay["trace"] = f"{info['os']}-seg{info['segment']}"
    return replay.assign(os=info["os"], profile=info["profile"], segment=info["segment"])


def measured_table(rows: pd.DataFrame) -> pd.DataFrame:
    totals = rows.groupby(GROUP, as_index=False).agg(
        segments=("segment", "nunique"),
        raw_seconds=("raw_seconds", "sum"), swing_seconds=("swing_seconds", "sum"),
        raw_payload_bytes=("raw_payload_bytes", "sum"), swing_payload_bytes=("swing_payload_bytes", "sum"),
        raw_heartbeat_bytes=("raw_heartbeat_bytes", "sum"), swing_heartbeat_bytes=("swing_heartbeat_bytes", "sum"),
    )
    totals["hours"] = totals["swing_seconds"] / 3600
    totals["raw_bytes_per_day"] = totals["raw_payload_bytes"] / totals["raw_seconds"] * traffic.SECONDS_PER_DAY
    totals["swing_bytes_per_day"] = totals["swing_payload_bytes"] / totals["swing_seconds"] * traffic.SECONDS_PER_DAY
    # Per-second rates, because the two agents may differ by a few seconds of run time.
    totals["x_measured"] = (1 - totals["swing_bytes_per_day"] / totals["raw_bytes_per_day"]) * 100
    return totals


def measured_y_table(errors: pd.DataFrame) -> pd.DataFrame:
    weighted = errors.assign(abs_sum=errors["mae"] * errors["samples"], sq_sum=errors["rmse"] ** 2 * errors["samples"])
    table = weighted.groupby([*GROUP, "metric"], as_index=False).agg(
        epsilon=("epsilon", "max"), samples=("samples", "sum"), missing=("missing", "sum"), extra=("extra", "sum"), filled=("filled", "sum"),
        y_max=("y_max", "max"), abs_sum=("abs_sum", "sum"), sq_sum=("sq_sum", "sum"), value_range=("value_range", "max"))
    table["mae"] = table["abs_sum"] / table["samples"]
    table["rmse"] = np.sqrt(table["sq_sum"] / table["samples"])
    table["y_norm_percent"] = table["y_max"] / table["value_range"].where(table["value_range"] > 0) * 100
    table["bound_ok"] = table["y_max"] <= table["epsilon"] * (1 + 1e-9) + 1e-12
    return table.drop(columns=["abs_sum", "sq_sum"])


def copy_traces(directories: list[Path], out: Path) -> None:
    for directory in directories:
        info = segment_info(directory)
        for variant in ("raw", "swing"):
            target = out / "datasets" / "live" / f"{info['os']}-{variant}" / f"seg{info['segment']}-{info['profile']}.csv.gz"
            target.parent.mkdir(parents=True, exist_ok=True)
            with open(directory / f"{variant}-trace.csv", "rb") as source, gzip.open(target, "wb") as sink:
                shutil.copyfileobj(source, sink)


def measured_markdown(measured: pd.DataFrame, measured_y: pd.DataFrame, date: str) -> str:
    lines = []
    for row in measured.itertuples():
        label = f"live {row.os} {row.profile}, {row.hours:.1f} h, two agents on one runner"
        for y in measured_y[(measured_y["os"] == row.os) & (measured_y["profile"] == row.profile)].itertuples():
            y_norm = "n/a" if pd.isna(y.y_norm_percent) else f"{y.y_norm_percent:.3f} %"
            lines.append(f"| {date} | live | {label} | {y.metric} | swing (stored) | {y.epsilon:.4g} | n/a | n/a | {y.y_max:.4g} | {y_norm} "
                         f"| measured Y of the stored samples, {y.samples} points, missing {y.missing} |")
        lines.append(f"| {date} | live | {label} | all 5 series | swing vs raw agent | live | n/a | {row.x_measured:.1f} % | per metric | per metric "
                     f"| measured payload_bytes: {row.swing_bytes_per_day / 1e6:.3f} MB/day against {row.raw_bytes_per_day / 1e6:.3f} MB/day |")
    return "\n".join(lines) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--artifacts", type=Path, required=True, help="directory with the downloaded live-*-seg* artifacts")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--percents", type=float, nargs="+", default=[0.1, 0.5, 1, 2, 5])
    parser.add_argument("--flush", type=int, default=30, help="reference flush interval (the live agents use 30 s)")
    parser.add_argument("--setting", default="1%", help="reference epsilon: a percent of the range like the dataset, or abs for the live epsilons")
    parser.add_argument("--hosts", type=int, default=1000, help="fleet size of the illustration table")
    parser.add_argument("--configuration", default="Debug", help="agent build configuration for the replay")
    parser.add_argument("--lang", default="en", choices=sorted(traffic_plots.TEXT), help="language of the figure labels")
    arguments = parser.parse_args()
    traffic_plots.set_language(arguments.lang)

    directories = segments(arguments.artifacts)
    dll = agent_dll(arguments.configuration)
    out = arguments.out
    out.mkdir(parents=True, exist_ok=True)
    date = dt.date.today().isoformat()

    rows, errors, replays = [], [], []
    for directory in directories:
        info = segment_info(directory)
        row, segment_errors = measured_segment(directory, info)
        rows.append(row)
        errors.extend(segment_errors)
        replays.append(replay_segment(dll, directory, info, out, arguments.percents))

    measured = measured_table(pd.DataFrame(rows))
    measured_y = measured_y_table(pd.DataFrame(errors))
    replay = pd.concat(replays, ignore_index=True)
    series, configs = traffic.summarize(replay, GROUP)
    levels = traffic.levels_table(configs, GROUP, arguments.flush, arguments.setting)
    tables = {
        "measured": measured, "measured_y": measured_y, "levels": levels,
        "metrics": traffic.metric_table(series, arguments.flush, arguments.setting),
        "tradeoff": traffic.tradeoff_table(series, arguments.flush),
        "flush": traffic.flush_table(configs, arguments.setting),
        "fleet": traffic.fleet_table(levels, GROUP, arguments.hosts),
        "violations": traffic.violations(series),
        "series_all": series, "configs_all": configs,
    }
    for name, table in tables.items():
        table.to_csv(out / f"{name}.csv", index=False)

    labels = {(r.os, r.profile): f"live {r.os} {r.profile}, {r.hours:.1f} h, replay of the swing agent trace, flush {arguments.flush} s"
              for r in measured.itertuples()}
    (out / "results_log.md").write_text(
        traffic.results_log_markdown(series, configs, GROUP, labels, arguments.flush, arguments.setting, date, "live")
        + measured_markdown(measured, measured_y, date), encoding="utf-8")

    traffic_plots.save(traffic_plots.plot_levels(levels, GROUP, traffic_plots.title("levels", "live", flush=arguments.flush, setting=arguments.setting)),
                      out, "levels")
    for (os_name, profile), part in tables["tradeoff"].groupby(GROUP):
        gorilla = series[(series["os"] == os_name) & (series["profile"] == profile) & (series["filter"] == "gorilla")
                         & (series["flush_seconds"] == arguments.flush)]
        traffic_plots.save(traffic_plots.plot_tradeoff(part, gorilla, traffic_plots.title("tradeoff", "live", group=f"{os_name} {profile}", flush=arguments.flush)),
                          out, f"tradeoff-{os_name}-{profile}")
    traffic_plots.save(traffic_plots.plot_flush(tables["flush"], GROUP, traffic_plots.title("flush", "live", setting=arguments.setting)), out, "flush")
    copy_traces(directories, out)

    print(measured.to_string(index=False, float_format=lambda v: f"{v:,.1f}"))
    print(measured_y.to_string(index=False, float_format=lambda v: f"{v:.4g}"))
    status = 0
    if not tables["violations"].empty or not measured_y["bound_ok"].all() or (measured_y[["missing", "extra"]].to_numpy() > 0).any():
        print("A bound is exceeded or a stored point is missing: see violations.csv and measured_y.csv", file=sys.stderr)
        status = 1
    print(f"Live report: {out}")
    return status


if __name__ == "__main__":
    sys.exit(main())

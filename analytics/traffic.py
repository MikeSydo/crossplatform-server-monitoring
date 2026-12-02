"""Pure calculations of the traffic analysis (bytes the agent sends, X next to Y). No database, no files.

Input is the CSV written by `Monitoring.Agent replay` (decision A39): one row per trace, configuration, and
metric with byte counters and reconstruction error sums. Rows of several traces (the segments of a live run,
or the seeds of a dataset) are added up per group before anything is derived, so a group is reported as one
long trace.

Definitions follow COURSEWORK_CONTEXT.md part B:
  level 1  JSON array of {"t":..,"v":..} objects (estimate from the trace)
  level 2  raw binary, 16 bytes per point, in the same envelope (baseline)
  level 3  Gorilla without a lossy filter (Y = 0)
  level 4  Swing (or Deadband) + Gorilla, Y_max <= epsilon
  X        = (1 - B(variant) / B(level 2)) * 100, from HTTP body bytes (headers and TLS excluded)
"""

from __future__ import annotations

import numpy as np
import pandas as pd

from common import METRICS
from metrics import BOUND_TOLERANCE, HEADER_BYTES, HYPOTHESIS, RAW_POINT_BYTES, SECTION_BYTES

SECONDS_PER_DAY = 86_400
CONFIG = ["flush_seconds", "filter", "setting"]
LEVELS = {"json": "level 1 (JSON)", "raw": "level 2 (raw binary)", "gorilla": "level 3 (Gorilla)",
          "swing": "level 4 (Swing + Gorilla)", "deadband": "level 4 (Deadband + Gorilla)"}
ADDITIVE = ["raw_points", "knots", "anchors", "sections", "stream_bytes", "json_bytes",
            "error_sum", "error_sum_squares", "compared", "missing", "extra", "filled"]


def setting_label(filter_name: str, epsilon_percent: float) -> str:
    """'1%' for an epsilon given as a share of the range, 'abs' for one given in metric units, '-' without epsilon."""
    if filter_name in ("raw", "gorilla"):
        return "-"
    return "abs" if pd.isna(epsilon_percent) else f"{epsilon_percent:g}%"


def prepare(replay: pd.DataFrame) -> pd.DataFrame:
    replay = replay.copy()
    if "filled" not in replay:
        # Seconds the reconstruction filled inside a missed tick; replays written before this column had none.
        replay["filled"] = 0
    replay["setting"] = [setting_label(f, p) for f, p in zip(replay["filter"], replay["epsilon_percent"])]
    return replay


def series_totals(replay: pd.DataFrame, group: list[str]) -> pd.DataFrame:
    """Counters and errors per group, configuration, and metric, added up over the traces of the group."""
    keys = [*group, *CONFIG, "metric"]
    sums = replay.groupby(keys, as_index=False).agg(
        **{column: (column, "sum") for column in ADDITIVE},
        epsilon_min=("epsilon", "min"),
        epsilon_max=("epsilon", "max"),
        epsilon_percent=("epsilon_percent", "first"),
        error_max=("error_max", "max"),
        value_min=("value_min", "min"),
        value_max=("value_max", "max"),
        traces=("trace", "nunique"),
    )
    # The bound is checked per trace against that trace's own float32 epsilon.
    bound = replay.assign(over=replay["error_max"] - replay["epsilon"]
                          - BOUND_TOLERANCE * np.maximum(1, replay[["value_min", "value_max"]].abs().max(axis=1)))
    sums = sums.merge(bound.groupby(keys, as_index=False)["over"].max(), on=keys)
    sums["bound_ok"] = sums["over"] <= 0
    return sums.drop(columns="over")


def trace_seconds(replay: pd.DataFrame) -> pd.Series:
    """Covered seconds of each trace: from its first to its last sample over all metrics."""
    spans = replay.groupby("trace").agg(first=("first_ts", "min"), last=("last_ts", "max"))
    return spans["last"] - spans["first"] + 1


def config_totals(replay: pd.DataFrame, group: list[str]) -> pd.DataFrame:
    """Batches and HTTP body bytes per group and configuration, added up over the traces of the group."""
    seconds = trace_seconds(replay).rename("seconds")
    per_trace = (replay.drop_duplicates(["trace", *CONFIG])[["trace", *group, *CONFIG, "batches", "body_bytes"]]
                 .merge(seconds, left_on="trace", right_index=True))
    json = replay.drop_duplicates(["trace", "metric"]).groupby("trace")["json_bytes"].sum().rename("json_body_bytes")
    per_trace = per_trace.merge(json, left_on="trace", right_index=True)
    return per_trace.groupby([*group, *CONFIG], as_index=False)[["batches", "body_bytes", "seconds", "json_body_bytes"]].sum()


def summarize(replay: pd.DataFrame, group: list[str]) -> tuple[pd.DataFrame, pd.DataFrame]:
    """Per-metric and whole-body X and Y of every configuration against raw binary (level 2) with the same flush."""
    replay = prepare(replay)
    series = series_totals(replay, group)
    configs = config_totals(replay, group)

    total_sections = series.groupby([*group, *CONFIG])["sections"].sum().rename("all_sections")
    series = series.merge(configs, on=[*group, *CONFIG]).merge(total_sections, on=[*group, *CONFIG])
    series["section_bytes"] = series["stream_bytes"] + SECTION_BYTES * series["sections"]
    # The 37-byte header of each batch is split over the metrics by their share of the sections.
    series["body_share_bytes"] = series["section_bytes"] + HEADER_BYTES * series["batches"] * series["sections"] / series["all_sections"]
    series["level2_bytes"] = RAW_POINT_BYTES * series["raw_points"]

    raw = series[series["filter"] == "raw"][[*group, "flush_seconds", "metric", "section_bytes", "body_share_bytes"]]
    raw = raw.rename(columns={"section_bytes": "raw_section_bytes", "body_share_bytes": "raw_body_share_bytes"})
    series = series.merge(raw, on=[*group, "flush_seconds", "metric"], how="left")
    series["x_streams"] = (1 - series["stream_bytes"] / series["level2_bytes"]) * 100
    series["x_sections"] = (1 - series["section_bytes"] / series["raw_section_bytes"]) * 100
    series["x_full_body"] = (1 - series["body_share_bytes"] / series["raw_body_share_bytes"]) * 100
    series["x_vs_json"] = (1 - series["body_share_bytes"] / series["json_bytes"]) * 100
    series["bytes_per_point"] = series["body_share_bytes"] / series["raw_points"]
    series["knot_percent"] = series["knots"] / series["raw_points"] * 100
    series["y_max"] = series["error_max"]
    series["mae"] = series["error_sum"] / series["compared"]
    series["rmse"] = np.sqrt(series["error_sum_squares"] / series["compared"])
    value_range = series["value_max"] - series["value_min"]
    series["y_norm_percent"] = np.where(value_range > 0, series["y_max"] / value_range.where(value_range > 0) * 100, np.nan)

    raw_configs = configs[configs["filter"] == "raw"][[*group, "flush_seconds", "body_bytes"]].rename(columns={"body_bytes": "raw_body_bytes"})
    configs = configs.merge(raw_configs, on=[*group, "flush_seconds"], how="left")
    configs["x_full_body"] = (1 - configs["body_bytes"] / configs["raw_body_bytes"]) * 100
    configs["x_vs_json"] = (1 - configs["body_bytes"] / configs["json_body_bytes"]) * 100
    configs["bytes_per_day"] = configs["body_bytes"] / configs["seconds"] * SECONDS_PER_DAY
    configs["raw_bytes_per_day"] = configs["raw_body_bytes"] / configs["seconds"] * SECONDS_PER_DAY
    configs["json_bytes_per_day"] = configs["json_body_bytes"] / configs["seconds"] * SECONDS_PER_DAY
    bound = series.groupby([*group, *CONFIG], as_index=False).agg(
        bound_ok=("bound_ok", "all"), missing=("missing", "sum"), extra=("extra", "sum"))
    configs = configs.merge(bound, on=[*group, *CONFIG])
    return series, configs


def reference(table: pd.DataFrame, flush_seconds: int, setting: str) -> pd.DataFrame:
    """Rows of the reference configuration: the given flush, the lossless levels, and the lossy filters at the setting."""
    rows = table[table["flush_seconds"] == flush_seconds]
    return rows[(rows["setting"] == "-") | (rows["setting"] == setting)]


def levels_table(configs: pd.DataFrame, group: list[str], flush_seconds: int, setting: str) -> pd.DataFrame:
    """Bytes per day of one host for every baseline level and the proposed pipeline, with X against level 2."""
    rows = reference(configs, flush_seconds, setting)
    out = []
    for keys, part in rows.groupby(group):
        keys = keys if isinstance(keys, tuple) else (keys,)
        base = dict(zip(group, keys))
        first = part.iloc[0]
        out.append({**base, "level": LEVELS["json"], "filter": "json", "bytes_per_day": first["json_bytes_per_day"],
                    "x_vs_level2": (1 - first["json_body_bytes"] / first["raw_body_bytes"]) * 100, "bound_ok": True})
        for name in ("raw", "gorilla", "swing", "deadband"):
            match = part[part["filter"] == name]
            if match.empty:
                continue
            row = match.iloc[0]
            out.append({**base, "level": LEVELS[name], "filter": name, "bytes_per_day": row["bytes_per_day"],
                        "x_vs_level2": row["x_full_body"], "bound_ok": bool(row["bound_ok"])})
    return pd.DataFrame(out)


def metric_table(series: pd.DataFrame, flush_seconds: int, setting: str) -> pd.DataFrame:
    """X and Y per metric at the reference configuration."""
    rows = reference(series, flush_seconds, setting)
    rows = rows[rows["filter"] != "raw"]
    columns = ["filter", "setting", "metric", "epsilon_min", "epsilon_max", "raw_points", "knot_percent", "bytes_per_point",
               "x_streams", "x_full_body", "x_vs_json", "y_max", "y_norm_percent", "mae", "rmse", "bound_ok"]
    return rows[[c for c in rows.columns if c not in columns] + columns]


def tradeoff_table(series: pd.DataFrame, flush_seconds: int) -> pd.DataFrame:
    """Every epsilon level of the lossy filters at one flush interval, per metric: X next to Y."""
    rows = series[(series["flush_seconds"] == flush_seconds) & series["setting"].str.endswith("%")]
    return rows.sort_values(["filter", "metric", "epsilon_percent"])


def flush_table(configs: pd.DataFrame, setting: str) -> pd.DataFrame:
    """X of the whole body against the flush interval: shorter flushes pay more header and first-knot bytes."""
    rows = configs[(configs["setting"] == setting) | (configs["filter"] == "gorilla")]
    return rows.sort_values(["filter", "flush_seconds"])


def violations(series: pd.DataFrame) -> pd.DataFrame:
    """Every series whose error exceeds its epsilon or whose reconstruction misses or adds a point. Must be empty."""
    return series[(~series["bound_ok"]) | (series["missing"] > 0) | (series["extra"] > 0)]


def hypothesis_verdict(x: float, metric: str) -> str:
    low, high = HYPOTHESIS[metric]
    return "below" if x < low else "above" if x > high else "within"


def fleet_table(levels: pd.DataFrame, group: list[str], hosts: int) -> pd.DataFrame:
    """Illustration for the written work: traffic of a fleet of identical hosts per day and per 30-day month."""
    fleet = levels[[*group, "level", "filter", "bytes_per_day", "x_vs_level2"]].copy()
    fleet["hosts"] = hosts
    fleet["gb_per_day"] = fleet["bytes_per_day"] * hosts / 1e9
    fleet["gb_per_month"] = fleet["gb_per_day"] * 30
    return fleet


def results_log_markdown(series: pd.DataFrame, configs: pd.DataFrame, group: list[str], label: dict[tuple, str],
                         flush_seconds: int, setting: str, date: str, analysis: str) -> str:
    """Rows of the GOAL.md Results log: one per group, metric, and filter, and one per group and filter
    over all metrics. X full body is the metric's share of the HTTP body against its raw share."""
    lines = [
        "| Date | Analysis | Trace | Metric | Filter | Epsilon | X streams only | X full body | Y_max | Y_norm | Notes |",
        "|---|---|---|---|---|---|---|---|---|---|---|",
    ]
    rows = reference(series, flush_seconds, setting)
    totals = reference(configs, flush_seconds, setting)
    for keys, part in rows.groupby(group):
        keys = keys if isinstance(keys, tuple) else (keys,)
        prefix = f"| {date} | {analysis} | {label[keys]} |"
        for metric in METRICS:
            for name in ("swing", "deadband", "gorilla"):
                match = part[(part["metric"] == metric) & (part["filter"] == name)]
                if match.empty:
                    continue
                r = match.iloc[0]
                if name == "gorilla":
                    epsilon, notes = "0", "lossless, level 3"
                else:
                    span = f"{r['epsilon_min']:.4g}" if r["epsilon_min"] == r["epsilon_max"] else f"{r['epsilon_min']:.4g} to {r['epsilon_max']:.4g}"
                    epsilon = span + ("" if setting == "abs" else f" ({setting} of range)")
                    notes = f"max Y_max/epsilon {r['y_max'] / r['epsilon_max']:.3f}" if r["epsilon_max"] > 0 else "epsilon 0"
                    if name == "swing":
                        notes += f", hypothesis {hypothesis_verdict(r['x_full_body'], metric)}"
                    if not r["bound_ok"]:
                        notes += ", BOUND VIOLATED"
                y_norm = "n/a" if pd.isna(r["y_norm_percent"]) else f"{r['y_norm_percent']:.3f} %"
                lines.append(f"{prefix} {metric} | {name} | {epsilon} | {r['x_streams']:.1f} % | {r['x_full_body']:.1f} % "
                             f"| {r['y_max']:.4g} | {y_norm} | {notes} |")
        total = totals
        for column, value in zip(group, keys):
            total = total[total[column] == value]
        for name in ("swing", "deadband", "gorilla"):
            match = total[total["filter"] == name]
            if not match.empty:
                r = match.iloc[0]
                lines.append(f"{prefix} all 5 series | {name} | as above | n/a | {r['x_full_body']:.1f} % | per metric | per metric "
                             f"| {r['bytes_per_day'] / 1e6:.3f} MB/day against {r['raw_bytes_per_day'] / 1e6:.3f} MB/day raw |")
    return "\n".join(lines) + "\n"

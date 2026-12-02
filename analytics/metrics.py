"""Pure calculations of the primary analysis. Every function takes and returns DataFrames, no database.

Definitions follow COURSEWORK_CONTEXT.md part B:
  X       = (1 - B(proposed) / B(baseline level 2)) * 100
  Y_max   = max |v - v_hat|, Y_norm = Y_max / (V_max - V_min) * 100
  MAE, RMSE over the original samples that were stored.
"""

from __future__ import annotations

import math

import numpy as np
import pandas as pd

from common import FILTERS, LOSSY_FILTERS, METRICS

RAW_POINT_BYTES = 16
SECTION_BYTES = 13
HEADER_BYTES = 37
# The first knot of every self-contained stream is written in full: 64-bit timestamp and 64-bit value.
FIRST_KNOT_BYTES = 16

# Working hypothesis of COURSEWORK_CONTEXT.md B1, X in percent.
HYPOTHESIS = {
    "cpu.usage": (30, 50),
    "mem.used": (50, 80),
    "disk.used": (50, 80),
    "net.rx": (30, 50),
    "net.tx": (30, 50),
}

# Relative rounding allowance for the bound check: epsilon is a float32 in the envelope, the
# reconstruction runs in float64.
BOUND_TOLERANCE = 1e-9


def error_metrics(original: pd.DataFrame, stored: pd.DataFrame) -> dict[str, float]:
    """Compares one stored series with its original trace. Both frames have timestamp and value columns.

    Timestamps present on one side only are counted as missing or extra and left out of the error.
    """
    merged = original[["timestamp", "value"]].merge(
        stored[["timestamp", "value"]], on="timestamp", how="outer", suffixes=("", "_stored"), indicator=True
    )
    both = merged[merged["_merge"] == "both"]
    error = (both["value"] - both["value_stored"]).abs().to_numpy()
    value_range = float(original["value"].max() - original["value"].min()) if len(original) else math.nan
    y_max = float(error.max()) if len(error) else math.nan
    return {
        "samples": int(len(both)),
        "missing": int((merged["_merge"] == "left_only").sum()),
        "extra": int((merged["_merge"] == "right_only").sum()),
        "value_range": value_range,
        "y_max": y_max,
        "y_norm_percent": y_max / value_range * 100 if value_range > 0 else math.nan,
        "mae": float(error.mean()) if len(error) else math.nan,
        "rmse": float(np.sqrt(np.mean(error**2))) if len(error) else math.nan,
    }


def reconstruct(knots: pd.DataFrame, filter_name: str, timestamps: np.ndarray) -> np.ndarray:
    """Value at each timestamp from the surrounding knots, by the rule of SignalReconstructor.ValueAt:
    step-hold for Deadband, linear interpolation for Swing and pass-through. A timestamp on a knot gets
    the knot value. Which knots are joined (run starts, T_max) is not decided here: call it only for
    timestamps the backend filled, which lie between two joined knots.
    """
    knot_ts = knots["timestamp"].to_numpy(dtype=np.int64)
    knot_values = knots["value"].to_numpy(dtype=np.float64)
    timestamps = np.asarray(timestamps, dtype=np.int64)
    previous = np.clip(np.searchsorted(knot_ts, timestamps, side="right") - 1, 0, len(knot_ts) - 1)
    following = np.clip(previous + 1, 0, len(knot_ts) - 1)
    on_knot = knot_ts[previous] == timestamps
    if filter_name == "deadband":
        values = knot_values[previous].copy()
    else:
        span = np.where(on_knot, 1, knot_ts[following] - knot_ts[previous])
        # Same operation order as the C# code, so the float64 result is identical.
        values = knot_values[previous] + (knot_values[following] - knot_values[previous]) * (
            timestamps - knot_ts[previous]
        ) / span
    values[on_knot] = knot_values[previous][on_knot]
    return values


def rule_deviation(stored: pd.DataFrame, filter_name: str) -> float:
    """Largest difference between the stored reconstructed points (kind 0) of one series and the value
    the reconstruction rule gives from the stored knots (kind 1). Zero when the backend followed the rule."""
    knots = stored[stored["kind"] == 1]
    interpolated = stored[stored["kind"] == 0]
    if interpolated.empty or knots.empty:
        return 0.0
    expected = reconstruct(knots, filter_name, interpolated["timestamp"].to_numpy())
    return float(np.abs(interpolated["value"].to_numpy() - expected).max())


def json_bytes_per_point(trace: pd.DataFrame) -> pd.Series:
    """Baseline level 1 estimate: the trace of each metric as a JSON array of {"t":...,"v":...} objects."""

    def number(value: float) -> str:
        # Shortest round-trip form, without a fraction for whole numbers, as JSON serializers write it.
        return str(int(value)) if float(value).is_integer() else repr(float(value))

    def size(group: pd.DataFrame) -> float:
        objects = sum(
            len('{"t":') + len(str(int(t))) + len(',"v":') + len(number(v)) + len("}")
            for t, v in zip(group["timestamp"], group["value"])
        )
        # Brackets plus one comma between objects.
        return (objects + 2 + max(len(group) - 1, 0)) / len(group)

    return trace.groupby("metric")[["timestamp", "value"]].apply(size)


def add_derived(x: pd.DataFrame) -> pd.DataFrame:
    """Adds per-series ratios to the rows of x_by_metric.sql."""
    x = x.copy()
    x["bytes_per_point"] = x["stream_bytes"] / x["raw_points"]
    x["filter_only_bytes_per_point"] = x["knots"] * RAW_POINT_BYTES / x["raw_points"]
    x["knot_percent"] = x["knots"] / x["raw_points"] * 100
    x["bits_per_knot"] = x["stream_bytes"] * 8 / x["knots"]
    x["anchor_percent"] = x["anchors"] / x["knots"] * 100
    x["first_knot_percent"] = x["sections"] * FIRST_KNOT_BYTES / x["stream_bytes"] * 100
    return x


def _ordered(table: pd.DataFrame) -> pd.DataFrame:
    """Sorts by the fixed metric and filter order, then epsilon."""
    keys = ["_metric", "_filter"] + [c for c in ("epsilon_percent", "flush_seconds") if c in table.columns]
    return (
        table.assign(
            _metric=table["metric"].map({m: i for i, m in enumerate(METRICS)}) if "metric" in table else 0,
            _filter=table["filter"].map({f: i for i, f in enumerate(FILTERS)}) if "filter" in table else 0,
        )
        .sort_values(keys)
        .drop(columns=["_metric", "_filter"])
        .reset_index(drop=True)
    )


def _at_reference(table: pd.DataFrame, epsilon_percent: float) -> pd.DataFrame:
    """Lossy filters at one epsilon level plus Gorilla alone (which has no epsilon)."""
    lossy = table["filter"].isin(LOSSY_FILTERS) & np.isclose(table["epsilon_percent"], epsilon_percent)
    return table[lossy | (table["filter"] == "gorilla")]


def tradeoff_table(x: pd.DataFrame, flush_seconds: int) -> pd.DataFrame:
    """X against epsilon per metric and filter at one flush interval: mean, minimum, and maximum over the seeds."""
    rows = add_derived(x[x["flush_seconds"] == flush_seconds])
    table = rows.groupby(["metric", "filter", "epsilon_percent"], as_index=False).agg(
        seeds=("seed", "nunique"),
        epsilon_min=("epsilon", "min"),
        epsilon_max=("epsilon", "max"),
        x_streams=("x_streams_percent", "mean"),
        x_streams_min=("x_streams_percent", "min"),
        x_streams_max=("x_streams_percent", "max"),
        x_sections=("x_sections_percent", "mean"),
        x_full_body=("x_full_body_percent", "mean"),
        knot_percent=("knot_percent", "mean"),
        bytes_per_point=("bytes_per_point", "mean"),
    )
    return _ordered(table)


def hypothesis_verdict(x_percent: float, metric: str) -> str:
    low, high = HYPOTHESIS[metric]
    return "below" if x_percent < low else "above" if x_percent > high else "within"


def hypothesis_table(tradeoff: pd.DataFrame, filter_name: str = "swing", column: str = "x_full_body") -> pd.DataFrame:
    """X of one filter at every epsilon level next to the hypothesis range of the metric."""
    rows = tradeoff[tradeoff["filter"] == filter_name]
    table = rows.pivot(index="metric", columns="epsilon_percent", values=column)
    table.columns = [f"X at {p:g} %" for p in table.columns]
    table.insert(0, "hypothesis", [f"{HYPOTHESIS[m][0]}-{HYPOTHESIS[m][1]} %" for m in table.index])
    return table.reindex(METRICS).reset_index()


def stage_table(x: pd.DataFrame, json_bytes: pd.Series, flush_seconds: int, epsilon_percent: float) -> pd.DataFrame:
    """Bytes per raw point after each stage, per metric, streams only: what the filter gives and what the codec gives."""
    rows = add_derived(_at_reference(x[x["flush_seconds"] == flush_seconds], epsilon_percent))
    means = rows.groupby(["metric", "filter"])[["bytes_per_point", "filter_only_bytes_per_point"]].mean()
    table = pd.DataFrame({"metric": METRICS})
    table["json (level 1)"] = table["metric"].map(json_bytes).astype(float)
    table["raw (level 2)"] = float(RAW_POINT_BYTES)
    table["gorilla (level 3)"] = [means.loc[(m, "gorilla"), "bytes_per_point"] for m in METRICS]
    for name in LOSSY_FILTERS:
        table[f"{name} only"] = [means.loc[(m, name), "filter_only_bytes_per_point"] for m in METRICS]
        table[f"{name} + gorilla"] = [means.loc[(m, name), "bytes_per_point"] for m in METRICS]
    return table


def flush_table(x: pd.DataFrame, body: pd.DataFrame, epsilon_percent: float) -> pd.DataFrame:
    """Effect of the flush interval at one epsilon level, over all metrics of a run: X of streams and of the
    whole body, the share of the body that is not stream (header and sections), and the first-knot cost."""
    per_run = (
        _at_reference(x, epsilon_percent)
        .groupby(["run_name", "filter", "flush_seconds", "seed"], as_index=False)
        .agg(stream_bytes=("stream_bytes", "sum"), level2_bytes=("level2_bytes", "sum"), sections=("sections", "sum"))
    )
    per_run["x_streams"] = (1 - per_run["stream_bytes"] / per_run["level2_bytes"]) * 100
    per_run["first_knot_percent"] = per_run["sections"] * FIRST_KNOT_BYTES / per_run["stream_bytes"] * 100
    per_run = per_run.merge(body[["run_name", "batches", "payload_bytes", "x_full_body_percent"]], on="run_name")
    per_run["envelope_percent"] = (1 - per_run["stream_bytes"] / per_run["payload_bytes"]) * 100
    table = per_run.groupby(["filter", "flush_seconds"], as_index=False).agg(
        batches=("batches", "mean"),
        x_streams=("x_streams", "mean"),
        x_full_body=("x_full_body_percent", "mean"),
        envelope_percent=("envelope_percent", "mean"),
        first_knot_percent=("first_knot_percent", "mean"),
    )
    return _ordered(table)


def knot_table(x: pd.DataFrame, samples: pd.DataFrame, flush_seconds: int) -> pd.DataFrame:
    """Knots, anchors, and run-start markers per metric, filter, and epsilon, with the cost of a knot in bits."""
    rows = add_derived(x[x["flush_seconds"] == flush_seconds])
    stored = samples.rename(columns={"role": "filter"})[["run_name", "filter", "metric", "knot_samples"]]
    rows = rows.merge(stored, on=["run_name", "filter", "metric"], how="left")
    rows["markers"] = rows["knots"] - rows["knot_samples"]
    table = rows.groupby(["metric", "filter", "epsilon_percent"], as_index=False).agg(
        raw_points=("raw_points", "mean"),
        knots=("knots", "mean"),
        knot_percent=("knot_percent", "mean"),
        anchors=("anchors", "mean"),
        anchor_percent=("anchor_percent", "mean"),
        markers=("markers", "mean"),
        bits_per_knot=("bits_per_knot", "mean"),
    )
    return _ordered(table)


def error_table(y: pd.DataFrame, flush_seconds: int) -> pd.DataFrame:
    """Reconstruction error per metric, filter, and epsilon level, worst case over the seeds.

    Epsilon is a percent of each seed's trace range, so the seeds have different epsilon values. The bound
    is judged per seed by y_max_over_epsilon; y_max and epsilon_max are the largest values over the seeds
    and need not come from the same seed.
    """
    rows = y[(y["flush_seconds"] == flush_seconds) & (y["role"] != "raw")]
    table = rows.groupby(["metric", "filter", "epsilon_percent"], as_index=False).agg(
        seeds=("seed", "nunique"),
        epsilon_min=("epsilon", "min"),
        epsilon_max=("epsilon", "max"),
        y_max=("y_max", "max"),
        y_max_over_epsilon=("y_max_over_epsilon", "max"),
        y_norm_percent=("y_norm_percent", "max"),
        mae=("mae", "mean"),
        rmse=("rmse", "mean"),
        rmse_over_epsilon=("rmse_over_epsilon", "max"),
        missing=("missing", "sum"),
        extra=("extra", "sum"),
        rule_deviation=("rule_deviation", "max"),
    )
    return _ordered(table)


def bound_violations(y: pd.DataFrame, relative_tolerance: float = BOUND_TOLERANCE) -> pd.DataFrame:
    """Series where Y_max exceeds epsilon, a lossless series is not exact, the stored timestamps differ from
    the original ones, or a stored point does not follow the reconstruction rule.

    Epsilon is stored as float32 and the reconstruction works in float64, so the comparison allows a relative
    rounding tolerance on the value range.
    """
    allowance = relative_tolerance * y["value_range"].clip(lower=1.0)
    return y[
        (y["y_max"] > y["epsilon"] + allowance)
        | (y["missing"] > 0)
        | (y["extra"] > 0)
        | (y["rule_deviation"] > allowance)
    ]


def _run_totals(x: pd.DataFrame, body: pd.DataFrame) -> pd.DataFrame:
    """X over all metrics of each run: streams from batch_series, full body from payload_bytes."""
    totals = x.groupby(["run_name", "filter", "epsilon_percent", "flush_seconds", "seed"], as_index=False).agg(
        stream_bytes=("stream_bytes", "sum"), level2_bytes=("level2_bytes", "sum")
    )
    totals["x_streams_percent"] = (1 - totals["stream_bytes"] / totals["level2_bytes"]) * 100
    return totals.merge(body[["run_name", "x_full_body_percent"]], on="run_name")


def results_log_markdown(
    x: pd.DataFrame,
    body: pd.DataFrame,
    y: pd.DataFrame,
    flush_seconds: int,
    epsilon_percent: float,
    date: str,
    trace_label: str,
    analysis: str = "mock sweep",
) -> str:
    """Rows of the GOAL.md Results log for the reference configuration: one per metric and filter, and one
    per filter over all metrics. X full body is the metric's true share of the HTTP body (header included)."""
    reference = _at_reference(x[x["flush_seconds"] == flush_seconds], epsilon_percent)
    x_rows = reference.groupby(["metric", "filter"]).agg(
        epsilon_min=("epsilon", "min"),
        epsilon_max=("epsilon", "max"),
        x_streams=("x_streams_percent", "mean"),
        x_full_body=("x_full_body_percent", "mean"),
    )
    y_ref = _at_reference(y[(y["flush_seconds"] == flush_seconds) & (y["role"] != "raw")], epsilon_percent)
    y_rows = y_ref.groupby(["metric", "filter"]).agg(
        y_max=("y_max", "max"), ratio=("y_max_over_epsilon", "max"), y_norm=("y_norm_percent", "max")
    )
    totals = _run_totals(reference, body).groupby("filter")[["x_streams_percent", "x_full_body_percent"]].mean()

    lines = [
        "| Date | Analysis | Trace | Metric | Filter | Epsilon | X streams only | X full body | Y_max | Y_norm | Notes |",
        "|---|---|---|---|---|---|---|---|---|---|---|",
    ]
    prefix = f"| {date} | {analysis} | {trace_label} |"
    for metric in METRICS:
        for name in FILTERS:
            if (metric, name) not in x_rows.index:
                continue
            xr, yr = x_rows.loc[(metric, name)], y_rows.loc[(metric, name)]
            if name == "gorilla":
                epsilon, notes = "0", "lossless, level 3"
            else:
                epsilon = f"{xr['epsilon_min']:.4g} to {xr['epsilon_max']:.4g} ({epsilon_percent:g} % of range)"
                notes = f"max Y_max/epsilon {yr['ratio']:.3f}"
                if name == "swing":
                    notes += f", hypothesis {hypothesis_verdict(xr['x_full_body'], metric)}"
            lines.append(
                f"{prefix} {metric} | {name} | {epsilon} | {xr['x_streams']:.1f} % | {xr['x_full_body']:.1f} % "
                f"| {yr['y_max']:.4g} | {yr['y_norm']:.3f} % | {notes} |"
            )
    for name in FILTERS:
        if name in totals.index:
            t = totals.loc[name]
            lines.append(
                f"{prefix} all 5 series | {name} | as above | {t['x_streams_percent']:.1f} % "
                f"| {t['x_full_body_percent']:.1f} % | per metric | per metric | payload_bytes against the raw host |"
            )
    return "\n".join(lines) + "\n"

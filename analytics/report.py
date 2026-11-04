"""Loads one sweep from the database and builds every table and figure of the primary analysis.

Usage, from the repository root, with ANALYTICS_DB_URL set:
    python analytics/report.py [--sweep-id ID] [--epsilon-percent 1] [--flush 30]

Output goes to analytics/results/tables and analytics/results/plots.
"""

from __future__ import annotations

import argparse
import datetime as dt
from typing import Callable

import matplotlib

matplotlib.use("Agg")

import matplotlib.pyplot as plt  # noqa: E402
import numpy as np  # noqa: E402
import pandas as pd  # noqa: E402
from sqlalchemy.engine import Engine  # noqa: E402

import metrics  # noqa: E402
import plots  # noqa: E402
from common import (  # noqa: E402
    METRICS,
    TABLES_DIR,
    create_db_engine,
    load_runs,
    load_trace,
    read_sql_file,
    save_table,
    sweep_prefix,
)

REFERENCE_EPSILON_PERCENT = 1.0
REFERENCE_FLUSH_SECONDS = 30
RUN_COLUMNS = ["run_name", "epsilon_percent", "flush_seconds", "seed"]


def load_counters(engine: Engine, runs: pd.DataFrame) -> tuple[pd.DataFrame, pd.DataFrame, pd.DataFrame]:
    """The three aggregate queries of analytics/sql, joined to the manifest and checked for consistency."""
    prefix = sweep_prefix(runs["sweep_id"].iloc[0])
    x = read_sql_file(engine, "x_by_metric.sql", sweep_prefix=prefix)
    body = read_sql_file(engine, "x_full_body_by_run.sql", sweep_prefix=prefix)
    samples = read_sql_file(engine, "sample_counts.sql", sweep_prefix=prefix)
    if x.empty:
        raise ValueError(f"The database holds no batches for sweep '{runs['sweep_id'].iloc[0]}'.")
    check_counters(runs, x, body)
    x = x.merge(runs[RUN_COLUMNS], on="run_name")
    body = body.merge(runs[RUN_COLUMNS], on="run_name")
    return x, body, samples


def check_counters(runs: pd.DataFrame, x: pd.DataFrame, body: pd.DataFrame) -> None:
    """Every run of the manifest is stored with five series, both hosts of a run saw the same samples, and the
    per-metric body shares add up to payload_bytes."""
    missing = set(runs["run_name"]) - set(body["run_name"])
    if missing:
        raise ValueError(f"{len(missing)} runs of the manifest have no stored batches, for example {sorted(missing)[0]}.")
    incomplete = x.groupby("run_name")["metric"].nunique()
    if (incomplete != len(METRICS)).any():
        raise ValueError(f"Runs without all {len(METRICS)} series: {list(incomplete[incomplete != len(METRICS)].index)[:3]}.")
    if (x["raw_points"] != x["baseline_raw_points"]).any():
        raise ValueError("The raw and optimized hosts of a run counted different raw points.")
    shares = x.groupby("run_name")["body_share_bytes"].sum()
    payload = body.set_index("run_name")["payload_bytes"]
    if not np.allclose(shares.reindex(payload.index), payload, rtol=0, atol=1e-6):
        raise ValueError("Header, sections, and streams do not add up to payload_bytes.")


def compute_errors(
    runs: pd.DataFrame,
    x: pd.DataFrame,
    load_samples: Callable[[str], pd.DataFrame],
    load_original: Callable[[str], pd.DataFrame],
) -> pd.DataFrame:
    """Y of every host and metric: the stored signal against the original trace exported by mock-feed, and the
    largest deviation of a stored reconstructed point from the reconstruction rule."""
    epsilon = x.set_index(["run_name", "metric"])["epsilon"]
    rows = []
    for run in runs.itertuples():
        original = load_original(run.trace_file)
        for role in ("raw", run.filter):
            stored = load_samples(f"{run.run_name}-{role}")
            for metric in METRICS:
                series = stored[stored["metric"] == metric]
                result = metrics.error_metrics(original[original["metric"] == metric], series)
                bound = 0.0 if role == "raw" else float(epsilon.get((run.run_name, metric), np.nan))
                rows.append(
                    {
                        "run_name": run.run_name,
                        "role": role,
                        "filter": run.filter,
                        "epsilon_percent": run.epsilon_percent,
                        "flush_seconds": run.flush_seconds,
                        "seed": run.seed,
                        "metric": metric,
                        "epsilon": bound,
                        **result,
                        "y_max_over_epsilon": result["y_max"] / bound if bound > 0 else np.nan,
                        "rmse_over_epsilon": result["rmse"] / bound if bound > 0 else np.nan,
                        "rule_deviation": metrics.rule_deviation(series, role),
                    }
                )
    return pd.DataFrame(rows)


def json_baseline(runs: pd.DataFrame, load_original: Callable[[str], pd.DataFrame]) -> pd.Series:
    """Baseline level 1 in bytes per point, averaged over the traces of the sweep."""
    sizes = [metrics.json_bytes_per_point(load_original(path)) for path in runs["trace_file"].unique()]
    return pd.concat(sizes, axis=1).mean(axis=1)


def trace_label(runs: pd.DataFrame, flush_seconds: int) -> str:
    seeds = sorted(int(s) for s in runs["seed"].unique())
    seed_text = f"{seeds[0]}-{seeds[-1]}" if len(seeds) > 1 else f"{seeds[0]}"
    return f"mock, seeds {seed_text}, {int(runs['duration_seconds'].iloc[0])} s, flush {flush_seconds} s"


def build_tables(
    runs: pd.DataFrame,
    x: pd.DataFrame,
    body: pd.DataFrame,
    samples: pd.DataFrame,
    y: pd.DataFrame,
    json_bytes: pd.Series,
    epsilon_percent: float,
    flush_seconds: int,
) -> dict[str, pd.DataFrame]:
    tradeoff = metrics.tradeoff_table(x, flush_seconds)
    return {
        "x_by_metric": metrics.add_derived(x),
        "x_full_body": body,
        "y_by_series": y,
        "tradeoff": tradeoff,
        "stages": metrics.stage_table(x, json_bytes, flush_seconds, epsilon_percent),
        "flush": metrics.flush_table(x, body, epsilon_percent),
        "knots": metrics.knot_table(x, samples, flush_seconds),
        "errors": metrics.error_table(y, flush_seconds),
        "violations": metrics.bound_violations(y),
        "hypothesis": metrics.hypothesis_table(tradeoff),
    }


def build_figures(tables: dict[str, pd.DataFrame], epsilon_percent: float, flush_seconds: int) -> dict[str, plt.Figure]:
    return {
        "tradeoff": plots.plot_tradeoff(tables["tradeoff"], flush_seconds),
        "stages": plots.plot_stages(tables["stages"], epsilon_percent),
        "flush": plots.plot_flush(tables["flush"], epsilon_percent),
        "knots": plots.plot_knots(tables["knots"], flush_seconds),
        "errors": plots.plot_errors(tables["errors"], flush_seconds),
    }


def build(engine: Engine, sweep_id: str | None, epsilon_percent: float, flush_seconds: int) -> dict[str, pd.DataFrame]:
    """Runs the whole analysis and saves every table and figure under analytics/results."""
    runs = load_runs(sweep_id)
    x, body, samples = load_counters(engine, runs)
    traces: dict[str, pd.DataFrame] = {}

    def load_original(path: str) -> pd.DataFrame:
        if path not in traces:
            traces[path] = load_trace(path)
        return traces[path]

    y = compute_errors(runs, x, lambda host: read_sql_file(engine, "samples_by_host.sql", host_name=host), load_original)
    tables = build_tables(runs, x, body, samples, y, json_baseline(runs, load_original), epsilon_percent, flush_seconds)
    for name, table in tables.items():
        save_table(table, name)
    log = metrics.results_log_markdown(
        x, body, y, flush_seconds, epsilon_percent, dt.date.today().isoformat(), trace_label(runs, flush_seconds)
    )
    (TABLES_DIR / "results_log.md").write_text(log, encoding="utf-8")
    for name, figure in build_figures(tables, epsilon_percent, flush_seconds).items():
        plots.save(figure, name)
        plt.close(figure)
    return tables


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--sweep-id", help="sweep to analyse, the most recent one by default")
    parser.add_argument("--epsilon-percent", type=float, default=REFERENCE_EPSILON_PERCENT, help="reference epsilon level")
    parser.add_argument("--flush", type=int, default=REFERENCE_FLUSH_SECONDS, help="reference flush interval")
    args = parser.parse_args()
    tables = build(create_db_engine(), args.sweep_id, args.epsilon_percent, args.flush)
    print(f"Tables and figures are in {TABLES_DIR.parent}")
    print(f"Error bound: {len(tables['y_by_series'])} series checked, {len(tables['violations'])} violations")
    print((TABLES_DIR / "results_log.md").read_text(encoding="utf-8"))


if __name__ == "__main__":
    main()

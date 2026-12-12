"""Rebuilds the figures of a finished traffic report from its CSV tables, without replaying the traces.

Use it to draw the figures again, for example with Ukrainian labels for the written coursework:

    python analytics/replot.py --report analytics/results/traffic/live --source live --lang uk --columns 2 --no-title --out <directory>
    python analytics/replot.py --report analytics/results/traffic/dataset/report --source dataset --lang uk --out <directory>

It reads levels.csv, tradeoff.csv, flush.csv, and series_all.csv written by live_report.py or dataset_report.py.
"""

from __future__ import annotations

import argparse
import sys
from pathlib import Path

import pandas as pd

import traffic_plots

GROUPS = {"live": ["os", "profile"], "dataset": ["profile"]}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--report", type=Path, required=True, help="directory with the report CSV tables")
    parser.add_argument("--source", choices=sorted(GROUPS), required=True)
    parser.add_argument("--out", type=Path, help="where to write the figures (default: the report directory)")
    parser.add_argument("--flush", type=int, default=30, help="reference flush interval of the report")
    parser.add_argument("--setting", default="1%", help="reference epsilon of the report")
    parser.add_argument("--lang", default="en", choices=sorted(traffic_plots.TEXT))
    parser.add_argument("--columns", type=int, help="panels per row of the levels and flush figures (default: one row)")
    parser.add_argument("--no-title", action="store_true", help="leave the figure title out, for a document caption")
    arguments = parser.parse_args()
    traffic_plots.set_language(arguments.lang)
    group, report, out = GROUPS[arguments.source], arguments.report, arguments.out or arguments.report

    levels = pd.read_csv(report / "levels.csv")
    tradeoff = pd.read_csv(report / "tradeoff.csv")
    flush = pd.read_csv(report / "flush.csv")
    series = pd.read_csv(report / "series_all.csv")
    source = arguments.source

    def title(*args, **values) -> str:
        return "" if arguments.no_title else traffic_plots.title(*args, **values)

    traffic_plots.save(traffic_plots.plot_levels(levels, group, title(
        "levels", source, flush=arguments.flush, setting=arguments.setting), arguments.columns), out, "levels")
    for keys, part in tradeoff.groupby(group):
        keys = keys if isinstance(keys, tuple) else (keys,)
        mask = (series["filter"] == "gorilla") & (series["flush_seconds"] == arguments.flush)
        for column, key in zip(group, keys):
            mask &= series[column] == key
        name = "-".join(str(k) for k in keys)
        traffic_plots.save(traffic_plots.plot_tradeoff(part, series[mask], title(
            "tradeoff", source, group=" ".join(str(k) for k in keys), flush=arguments.flush)), out, f"tradeoff-{name}")
    traffic_plots.save(traffic_plots.plot_flush(flush, group, title(
        "flush", source, setting=arguments.setting), arguments.columns), out, "flush")
    print(f"Figures: {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

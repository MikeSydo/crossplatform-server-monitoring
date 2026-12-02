"""Figures of the traffic analysis. Every function takes a table from traffic.py and returns a Figure."""

from __future__ import annotations

from pathlib import Path

import matplotlib

matplotlib.use("Agg")

import matplotlib.pyplot as plt  # noqa: E402
import pandas as pd  # noqa: E402
from matplotlib.figure import Figure  # noqa: E402

from common import METRICS  # noqa: E402
from metrics import HYPOTHESIS  # noqa: E402
from plots import COLORS, INK  # noqa: E402

LEVEL_COLORS = {"json": "#999999", "raw": INK, "gorilla": COLORS["gorilla"], "swing": COLORS["swing"], "deadband": COLORS["deadband"]}


def save(figure: Figure, directory: Path, name: str) -> None:
    directory.mkdir(parents=True, exist_ok=True)
    figure.savefig(directory / f"{name}.png", dpi=150, bbox_inches="tight")
    plt.close(figure)


def _bytes(value: float) -> str:
    for unit, size in (("GB", 1e9), ("MB", 1e6), ("KB", 1e3)):
        if value >= size:
            return f"{value / size:.2f} {unit}"
    return f"{value:.0f} B"


def plot_levels(levels: pd.DataFrame, group: list[str], title: str) -> Figure:
    """Bytes per day of one host for every level, one panel per group, with X against level 2 on each bar."""
    groups = list(levels.groupby(group, sort=True))
    figure, axes = plt.subplots(1, len(groups), figsize=(4.2 * len(groups), 3.8), squeeze=False, sharey=True)
    figure.suptitle(title)
    for axis, (keys, part) in zip(axes[0], groups):
        names = list(part["filter"])
        bars = axis.bar(range(len(part)), part["bytes_per_day"] / 1e6, color=[LEVEL_COLORS[n] for n in names])
        for bar, (_, row) in zip(bars, part.iterrows()):
            label = _bytes(row["bytes_per_day"]) + ("" if row["filter"] == "raw" else f"\nX {row['x_vs_level2']:.1f} %")
            axis.annotate(label, (bar.get_x() + bar.get_width() / 2, bar.get_height()), ha="center", va="bottom", fontsize=7)
        axis.set_xticks(range(len(part)))
        axis.set_xticklabels(names, rotation=20)
        axis.set_title(" / ".join(str(k) for k in (keys if isinstance(keys, tuple) else (keys,))))
        axis.grid(True, axis="y", alpha=0.3)
    axes[0][0].set_ylabel("MB per day per host (HTTP body)")
    figure.tight_layout()
    return figure


def plot_tradeoff(tradeoff: pd.DataFrame, gorilla: pd.DataFrame, title: str) -> Figure:
    """Top: X of the metric's body share against epsilon. Bottom: Y_norm, which stays at or below epsilon."""
    figure, axes = plt.subplots(2, len(METRICS), figsize=(3.6 * len(METRICS), 6.4), squeeze=False, sharex=True)
    figure.suptitle(title)
    levels = sorted(tradeoff["epsilon_percent"].dropna().unique())
    for column, metric in enumerate(METRICS):
        top, bottom = axes[0][column], axes[1][column]
        low, high = HYPOTHESIS[metric]
        top.axhspan(low, high, color="#BBBBBB", alpha=0.3, label="hypothesis")
        for name in ("swing", "deadband"):
            rows = tradeoff[(tradeoff["metric"] == metric) & (tradeoff["filter"] == name)].sort_values("epsilon_percent")
            if rows.empty:
                continue
            top.plot(rows["epsilon_percent"], rows["x_full_body"], marker="o", color=COLORS[name], label=f"{name} + gorilla")
            bottom.plot(rows["epsilon_percent"], rows["y_norm_percent"], marker="o", color=COLORS[name], label=name)
        lossless = gorilla[gorilla["metric"] == metric]
        if not lossless.empty:
            top.axhline(lossless["x_full_body"].iloc[0], color=COLORS["gorilla"], linestyle=":", label="gorilla only (Y = 0)")
        if levels:
            bottom.plot(levels, levels, color=INK, linestyle="--", linewidth=1, label="Y_norm = epsilon")
        top.set_title(metric)
        top.set_ylim(top=100)
        for axis in (top, bottom):
            axis.set_xscale("log")
            axis.grid(True, alpha=0.3)
            if levels:
                axis.set_xticks(levels)
                axis.set_xticklabels([f"{p:g}" for p in levels])
                axis.minorticks_off()
        bottom.set_xlabel("epsilon, % of the trace range")
    axes[0][0].set_ylabel("X against raw binary, %")
    axes[1][0].set_ylabel("Y_norm, % of the range")
    # A legend on every panel, so any panel cut out for the written work still explains its lines.
    for axis in axes[0]:
        axis.legend(fontsize=6.5, loc="lower right")
    for axis in axes[1]:
        axis.legend(fontsize=6.5, loc="upper left")
    figure.tight_layout()
    return figure


def plot_flush(flush: pd.DataFrame, group: list[str], title: str) -> Figure:
    """X of the whole body against the flush interval."""
    groups = list(flush.groupby(group, sort=True))
    figure, axes = plt.subplots(1, len(groups), figsize=(3.8 * len(groups), 3.4), squeeze=False, sharey=True)
    figure.suptitle(title)
    for axis, (keys, part) in zip(axes[0], groups):
        for name, rows in part.groupby("filter"):
            if name in COLORS:
                axis.plot(rows["flush_seconds"], rows["x_full_body"], marker="o", color=COLORS[name], label=name)
        axis.set_title(" / ".join(str(k) for k in (keys if isinstance(keys, tuple) else (keys,))))
        axis.set_xlabel("flush interval, s")
        axis.grid(True, alpha=0.3)
    axes[0][0].set_ylabel("X of the HTTP body, %")
    for axis in axes[0]:
        axis.legend(fontsize=7)
    figure.tight_layout()
    return figure

"""Figures of the primary analysis. Every function takes a table from metrics.py and returns a Figure."""

from __future__ import annotations

import matplotlib.pyplot as plt
import numpy as np
import pandas as pd
from matplotlib.figure import Figure

from common import LOSSY_FILTERS, METRICS, PLOTS_DIR
from metrics import HYPOTHESIS

# Okabe-Ito hues, checked for colour-vision deficiency separation. Colour follows the filter in every figure.
COLORS = {"swing": "#0072B2", "deadband": "#D55E00", "gorilla": "#009E73"}
INK = "#52514e"


def save(figure: Figure, name: str) -> None:
    PLOTS_DIR.mkdir(parents=True, exist_ok=True)
    figure.savefig(PLOTS_DIR / f"{name}.png", dpi=150, bbox_inches="tight")


def _metric_axes(title: str, ylabel: str, rows: int = 1) -> tuple[Figure, np.ndarray]:
    figure, axes = plt.subplots(rows, len(METRICS), figsize=(3.6 * len(METRICS), 3.4 * rows), squeeze=False, sharey="row")
    figure.suptitle(title)
    for row in axes:
        row[0].set_ylabel(ylabel)
    return figure, axes


def _epsilon_axis(axis: plt.Axes, levels: list[float]) -> None:
    axis.set_xscale("log")
    axis.set_xticks(levels)
    axis.set_xticklabels([f"{p:g}" for p in levels])
    axis.minorticks_off()
    axis.set_xlabel("epsilon, % of the trace range")
    axis.grid(True, alpha=0.3)


def _lossy(table: pd.DataFrame, metric: str, name: str) -> pd.DataFrame:
    return table[(table["metric"] == metric) & (table["filter"] == name)].sort_values("epsilon_percent")


def _gorilla(table: pd.DataFrame, metric: str) -> pd.DataFrame:
    return table[(table["metric"] == metric) & (table["filter"] == "gorilla")]


def plot_tradeoff(tradeoff: pd.DataFrame, flush_seconds: int) -> Figure:
    """X of the full body (solid) and of the streams (dashed) against epsilon, with Gorilla alone and the
    hypothesis range of the metric."""
    figure, axes = _metric_axes(f"Traffic reduction against the error bound (flush {flush_seconds} s)", "X, %")
    levels = sorted(tradeoff.loc[tradeoff["filter"].isin(LOSSY_FILTERS), "epsilon_percent"].unique())
    for axis, metric in zip(axes[0], METRICS):
        low, high = HYPOTHESIS[metric]
        axis.axhspan(low, high, color="#BBBBBB", alpha=0.3, label="hypothesis")
        for name in LOSSY_FILTERS:
            rows = _lossy(tradeoff, metric, name)
            axis.plot(rows["epsilon_percent"], rows["x_full_body"], marker="o", color=COLORS[name], label=f"{name} + gorilla, body")
            axis.plot(rows["epsilon_percent"], rows["x_streams"], linestyle="--", color=COLORS[name], label=f"{name} + gorilla, streams")
        gorilla = _gorilla(tradeoff, metric)
        if not gorilla.empty:
            axis.axhline(gorilla["x_full_body"].iloc[0], color=COLORS["gorilla"], linestyle=":", label="gorilla only (Y = 0), body")
        axis.set_title(metric)
        axis.set_ylim(top=100)
        _epsilon_axis(axis, levels)
    axes[0][-1].legend(fontsize=7, loc="lower right")
    figure.tight_layout()
    return figure


def plot_stages(stages: pd.DataFrame, epsilon_percent: float) -> Figure:
    """Bytes per raw point after each stage, one panel per metric, on a logarithmic axis."""
    columns = [c for c in stages.columns if c != "metric"]
    figure, axes = plt.subplots(1, len(METRICS), figsize=(3.6 * len(METRICS), 3.6), sharey=True)
    positions = np.arange(len(columns))
    for axis, (_, row) in zip(axes, stages.iterrows()):
        values = row[columns].astype(float).to_numpy()
        bars = axis.barh(positions, values, height=0.7, color=COLORS["swing"])
        axis.bar_label(bars, fmt="%.2f", fontsize=7, padding=2, color=INK)
        axis.set_xscale("log")
        axis.set_title(row["metric"])
        axis.set_xlabel("bytes per raw point")
        axis.grid(True, axis="x", alpha=0.3)
        axis.margins(x=0.3)
    axes[0].set_yticks(positions)
    axes[0].set_yticklabels(columns)
    axes[0].invert_yaxis()
    figure.suptitle(f"Bytes per raw point after each stage, streams only (lossy filters at {epsilon_percent:g} % of the range)")
    figure.tight_layout()
    return figure


def plot_flush(flush: pd.DataFrame, epsilon_percent: float) -> Figure:
    """What the flush interval costs: X of the body and of the streams, and the share of fixed bytes."""
    figure, (left, right) = plt.subplots(1, 2, figsize=(11, 3.8))
    for name, rows in flush.groupby("filter"):
        color = COLORS.get(name, "black")
        left.plot(rows["flush_seconds"], rows["x_full_body"], marker="o", color=color, label=f"{name}, full body")
        left.plot(rows["flush_seconds"], rows["x_streams"], marker="o", linestyle="--", color=color, label=f"{name}, streams only")
        right.plot(rows["flush_seconds"], rows["envelope_percent"], marker="o", color=color, label=f"{name}, header and sections")
        right.plot(rows["flush_seconds"], rows["first_knot_percent"], marker="o", linestyle="--", color=color, label=f"{name}, first knots")
    left.set_title(f"X over all metrics (epsilon {epsilon_percent:g} % of the range)")
    left.set_ylabel("X, %")
    right.set_title("Fixed bytes of self-contained batches")
    right.set_ylabel("% of body (header, sections), % of streams (first knots)")
    for axis in (left, right):
        axis.set_xlabel("flush interval, s")
        axis.set_xticks(sorted(flush["flush_seconds"].unique()))
        axis.grid(True, alpha=0.3)
        axis.legend(fontsize=7)
    figure.tight_layout()
    return figure


def plot_knots(knots: pd.DataFrame, flush_seconds: int) -> Figure:
    """Swing against Deadband: share of samples kept as knots, and the cost of one knot after Gorilla."""
    figure, axes = _metric_axes(f"Knots kept and their cost (flush {flush_seconds} s)", "", rows=2)
    levels = sorted(knots.loc[knots["filter"].isin(LOSSY_FILTERS), "epsilon_percent"].unique())
    for column, metric in enumerate(METRICS):
        for row, value in enumerate(("knot_percent", "bits_per_knot")):
            axis = axes[row][column]
            for name in LOSSY_FILTERS:
                rows = _lossy(knots, metric, name)
                axis.plot(rows["epsilon_percent"], rows[value], marker="o", color=COLORS[name], label=name)
            gorilla = _gorilla(knots, metric)
            if not gorilla.empty:
                axis.axhline(gorilla[value].iloc[0], color=COLORS["gorilla"], linestyle="--", label="gorilla only")
            if row == 0:
                axis.set_title(metric)
            _epsilon_axis(axis, levels)
    axes[0][0].set_ylabel("knots, % of raw samples")
    axes[1][0].set_ylabel("bits per knot")
    axes[0][-1].legend(fontsize=7)
    figure.tight_layout()
    return figure


def plot_errors(errors: pd.DataFrame, flush_seconds: int) -> Figure:
    """How much of the error budget is used, per seed: Y_max and RMSE divided by epsilon. Y_max must stay at
    or below 1."""
    figure, axes = _metric_axes(f"Reconstruction error relative to epsilon, worst seed (flush {flush_seconds} s)", "error / epsilon")
    levels = sorted(errors.loc[errors["filter"].isin(LOSSY_FILTERS), "epsilon_percent"].unique())
    for axis, metric in zip(axes[0], METRICS):
        for name in LOSSY_FILTERS:
            rows = _lossy(errors, metric, name)
            axis.plot(rows["epsilon_percent"], rows["y_max_over_epsilon"], marker="o", color=COLORS[name], label=f"{name}, Y_max")
            axis.plot(rows["epsilon_percent"], rows["rmse_over_epsilon"], marker="s", linestyle="--", color=COLORS[name], label=f"{name}, RMSE")
        axis.axhline(1.0, color="black", linewidth=0.8)
        axis.set_title(metric)
        axis.set_ylim(0, 1.1)
        _epsilon_axis(axis, levels)
    axes[0][-1].legend(fontsize=7, loc="lower left")
    figure.tight_layout()
    return figure

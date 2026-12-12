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

# Labels of the figures. "en" is the default; "uk" gives the Ukrainian figures of the written coursework.
TEXT = {
    "en": {
        "levels_y": "MB per day per host (HTTP body)", "hypothesis": "hypothesis minimum",
        "lossy": "{name} + gorilla", "gorilla_only": "gorilla only (Y = 0)", "diagonal": "Y_norm = epsilon",
        "eps_x": "epsilon, % of the trace range", "x_y": "X against raw binary, %", "ynorm_y": "Y_norm, % of the range",
        "flush_x": "flush interval, s", "flush_y": "X of the HTTP body, %",
        "units": (("GB", 1e9), ("MB", 1e6), ("KB", 1e3), ("B", 1)), "decimal": ".",
        "names": {}, "groups": {},
        "title_levels": "{source}: traffic of one host per day (flush {flush} s, {setting})",
        "title_tradeoff": "{source} {group}: X against Y (flush {flush} s)",
        "title_flush": "{source}: X against the flush interval ({setting})",
        "sources": {"live": "Live", "dataset": "Dataset"},
    },
    "uk": {
        "levels_y": "МБ на хост за добу (тіло HTTP)", "hypothesis": "мінімум за гіпотезою",
        "lossy": "{name} + Gorilla", "gorilla_only": "лише Gorilla (Y = 0)", "diagonal": "Y_norm = ε",
        "eps_x": "ε, % діапазону траси", "x_y": "X відносно рівня 2, %", "ynorm_y": "Y_norm, % діапазону",
        "flush_x": "інтервал скидання, с", "flush_y": "X тіла HTTP, %",
        "units": (("ГБ", 1e9), ("МБ", 1e6), ("КБ", 1e3), ("Б", 1)), "decimal": ",",
        "names": {"json": "JSON", "raw": "бінарний формат", "gorilla": "Gorilla", "swing": "Swing", "deadband": "Deadband"},
        "groups": {"idle": "простій", "load": "навантаження", "mixed": "змішаний", "linux": "Linux", "windows": "Windows"},
        "title_levels": "{source}: трафік одного хоста за добу (скидання {flush} с, ε = {setting})",
        "title_tradeoff": "{source}, {group}: X і похибка залежно від ε (скидання {flush} с)",
        "title_flush": "{source}: X залежно від інтервалу скидання (ε = {setting})",
        "sources": {"live": "GitHub Actions", "dataset": "Набір даних"},
    },
}
_lang = "en"


def set_language(lang: str) -> None:
    global _lang
    if lang not in TEXT:
        raise ValueError(f"unknown language {lang!r}, expected one of {sorted(TEXT)}")
    _lang = lang


def text(key: str, **values) -> str:
    value = TEXT[_lang][key]
    return value.format(**values) if values else value


def _name(name: str) -> str:
    return TEXT[_lang]["names"].get(name, name)


def _group(keys) -> str:
    keys = keys if isinstance(keys, tuple) else (keys,)
    return " / ".join(TEXT[_lang]["groups"].get(str(k), str(k)) for k in keys)


def _number(value: float, digits: int) -> str:
    return f"{value:.{digits}f}".replace(".", TEXT[_lang]["decimal"])


def _decimal_axes(*axes) -> None:
    """Uses the language's decimal separator on the y tick labels."""
    if TEXT[_lang]["decimal"] == ".":
        return
    from matplotlib.ticker import FuncFormatter
    for axis in axes:
        axis.yaxis.set_major_formatter(FuncFormatter(lambda v, _: f"{v:g}".replace(".", TEXT[_lang]["decimal"])))


def title(kind: str, source: str, **values) -> str:
    """Figure title in the current language; source is "live" or "dataset"."""
    if "group" in values:
        values["group"] = _group(tuple(values["group"].split(" ")))
    return text(f"title_{kind}", source=TEXT[_lang]["sources"][source], **values)


def save(figure: Figure, directory: Path, name: str) -> None:
    directory.mkdir(parents=True, exist_ok=True)
    figure.savefig(directory / f"{name}.png", dpi=150, bbox_inches="tight")
    plt.close(figure)


def _bytes(value: float) -> str:
    for unit, size in TEXT[_lang]["units"]:
        if value >= size or size == 1:
            return f"{_number(value / size, 0 if size == 1 else 2)} {unit}"
    return ""


def _grid(count: int, columns: int | None, width: float, height: float):
    """Panels in rows of `columns` (default: all in one row); returns the figure, the flat axes, and the first column."""
    columns = min(columns or count, count)
    rows = -(-count // columns)
    figure, axes = plt.subplots(rows, columns, figsize=(width * columns, height * rows), squeeze=False, sharey=True)
    flat = list(axes.flat)
    for axis in flat[count:]:
        axis.set_visible(False)
    return figure, flat[:count], [row[0] for row in axes]


def _suptitle(figure: Figure, title: str) -> None:
    if title:
        figure.suptitle(title)


def plot_levels(levels: pd.DataFrame, group: list[str], title: str, columns: int | None = None) -> Figure:
    """Bytes per day of one host for every level, one panel per group, with X against level 2 on each bar."""
    groups = list(levels.groupby(group, sort=True))
    figure, flat, first = _grid(len(groups), columns, 4.2, 3.8)
    _suptitle(figure, title)
    for axis, (keys, part) in zip(flat, groups):
        names = list(part["filter"])
        bars = axis.bar(range(len(part)), part["bytes_per_day"] / 1e6, color=[LEVEL_COLORS[n] for n in names])
        for bar, (_, row) in zip(bars, part.iterrows()):
            label = _bytes(row["bytes_per_day"]) + ("" if row["filter"] == "raw" else f"\nX {_number(row['x_vs_level2'], 1)} %")
            axis.annotate(label, (bar.get_x() + bar.get_width() / 2, bar.get_height()), ha="center", va="bottom", fontsize=7)
        axis.set_xticks(range(len(part)))
        axis.set_xticklabels([_name(n) for n in names], rotation=20, ha="right", rotation_mode="anchor")
        axis.set_title(_group(keys))
        axis.grid(True, axis="y", alpha=0.3)
        _decimal_axes(axis)
    for axis in first:
        axis.set_ylabel(text("levels_y"))
    figure.tight_layout()
    return figure


def plot_tradeoff(tradeoff: pd.DataFrame, gorilla: pd.DataFrame, title: str) -> Figure:
    """Top: X of the metric's body share against epsilon. Bottom: Y_norm, which stays at or below epsilon."""
    figure, axes = plt.subplots(2, len(METRICS), figsize=(3.6 * len(METRICS), 6.4), squeeze=False, sharex=True)
    _suptitle(figure, title)
    levels = sorted(tradeoff["epsilon_percent"].dropna().unique())
    for column, metric in enumerate(METRICS):
        top, bottom = axes[0][column], axes[1][column]
        # The hypothesis is a minimum expected level, so the figure marks only its lower bound.
        low = HYPOTHESIS[metric][0]
        top.axhline(low, color="#999999", linestyle="-.", linewidth=1, label=text("hypothesis"))
        for name in ("swing", "deadband"):
            rows = tradeoff[(tradeoff["metric"] == metric) & (tradeoff["filter"] == name)].sort_values("epsilon_percent")
            if rows.empty:
                continue
            top.plot(rows["epsilon_percent"], rows["x_full_body"], marker="o", color=COLORS[name], label=text("lossy", name=_name(name)))
            bottom.plot(rows["epsilon_percent"], rows["y_norm_percent"], marker="o", color=COLORS[name], label=_name(name))
        lossless = gorilla[gorilla["metric"] == metric]
        if not lossless.empty:
            top.axhline(lossless["x_full_body"].iloc[0], color=COLORS["gorilla"], linestyle=":", label=text("gorilla_only"))
        if levels:
            bottom.plot(levels, levels, color=INK, linestyle="--", linewidth=1, label=text("diagonal"))
        top.set_title(metric)
        top.set_ylim(top=100)
        for axis in (top, bottom):
            axis.set_xscale("log")
            axis.grid(True, alpha=0.3)
            if levels:
                axis.set_xticks(levels)
                axis.set_xticklabels([f"{p:g}".replace(".", TEXT[_lang]["decimal"]) for p in levels])
                axis.minorticks_off()
            _decimal_axes(axis)
        bottom.set_xlabel(text("eps_x"))
    axes[0][0].set_ylabel(text("x_y"))
    axes[1][0].set_ylabel(text("ynorm_y"))
    # A legend on every panel, so any panel cut out for the written work still explains its lines.
    for axis in axes[0]:
        axis.legend(fontsize=6.5, loc="lower right")
    for axis in axes[1]:
        axis.legend(fontsize=6.5, loc="upper left")
    figure.tight_layout()
    return figure


def plot_flush(flush: pd.DataFrame, group: list[str], title: str, columns: int | None = None) -> Figure:
    """X of the whole body against the flush interval."""
    groups = list(flush.groupby(group, sort=True))
    figure, flat, first = _grid(len(groups), columns, 3.8, 3.4)
    _suptitle(figure, title)
    for axis, (keys, part) in zip(flat, groups):
        for name, rows in part.groupby("filter"):
            if name in COLORS:
                axis.plot(rows["flush_seconds"], rows["x_full_body"], marker="o", color=COLORS[name], label=_name(name))
        axis.set_title(_group(keys))
        axis.set_xlabel(text("flush_x"))
        axis.grid(True, alpha=0.3)
        _decimal_axes(axis)
    for axis in first:
        axis.set_ylabel(text("flush_y"))
    for axis in flat:
        axis.legend(fontsize=7)
    figure.tight_layout()
    return figure

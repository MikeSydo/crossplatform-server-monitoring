"""Paths, database access, run names, and the sweep manifest shared by the analysis scripts."""

from __future__ import annotations

import os
from pathlib import Path

import pandas as pd
from sqlalchemy import create_engine, text
from sqlalchemy.engine import Engine

ANALYTICS_DIR = Path(__file__).resolve().parent
REPO_ROOT = ANALYTICS_DIR.parent
SQL_DIR = ANALYTICS_DIR / "sql"
RESULTS_DIR = ANALYTICS_DIR / "results"
TRACES_DIR = RESULTS_DIR / "traces"
TABLES_DIR = RESULTS_DIR / "tables"
PLOTS_DIR = RESULTS_DIR / "plots"
RUNS_FILE = RESULTS_DIR / "runs.csv"
# Datasets of the traffic analysis (month traces gitignored, manifests and live traces in git) and their results.
DATASETS_DIR = ANALYTICS_DIR / "datasets"
TRAFFIC_DIR = RESULTS_DIR / "traffic"
AGENT_PROJECT = REPO_ROOT / "src" / "Monitoring.Agent" / "Monitoring.Agent.csproj"

DB_URL_VARIABLE = "ANALYTICS_DB_URL"

# Metric kind IDs of protocol v1 (decision A17) and their codes in telemetry.metric_kind.
METRIC_CODES = {1: "cpu.usage", 2: "mem.used", 3: "disk.used", 4: "net.rx", 5: "net.tx"}
METRICS = list(METRIC_CODES.values())
LOSSY_FILTERS = ["swing", "deadband"]
FILTERS = [*LOSSY_FILTERS, "gorilla"]


def create_db_engine() -> Engine:
    """Connects with the URL from ANALYTICS_DB_URL. The URL is never read from a file and never printed."""
    url = os.environ.get(DB_URL_VARIABLE)
    if not url:
        raise RuntimeError(
            f"Set the {DB_URL_VARIABLE} environment variable, "
            "for example postgresql+psycopg2://USER:PASSWORD@127.0.0.1:5432/monitoring"
        )
    return create_engine(url)


def read_sql_file(engine: Engine, name: str, **params: object) -> pd.DataFrame:
    """Runs one query from analytics/sql and returns its rows."""
    query = (SQL_DIR / name).read_text(encoding="utf-8")
    with engine.connect() as connection:
        return pd.read_sql_query(text(query), connection, params=params)


def sweep_prefix(sweep_id: str) -> str:
    """Common start of every host name of one sweep. The SQL selects a sweep by it."""
    return f"sweep-{sweep_id}-"


def run_name(sweep_id: str, filter_name: str, epsilon_percent: float, flush_seconds: int, seed: int) -> str:
    """Name passed to mock-feed --name. mock-feed appends -raw and -<filter> to name its two hosts."""
    return f"{sweep_prefix(sweep_id)}{filter_name}-p{epsilon_percent:g}-f{flush_seconds}-s{seed}"


def load_runs(sweep_id: str | None = None) -> pd.DataFrame:
    """Reads the manifest written by run_sweep.py. Without a sweep ID the most recent sweep is returned."""
    if not RUNS_FILE.exists():
        raise FileNotFoundError(f"{RUNS_FILE} does not exist. Run analytics/run_sweep.py first.")
    runs = pd.read_csv(RUNS_FILE, dtype={"sweep_id": str})
    if sweep_id is None:
        sweep_id = runs["sweep_id"].iloc[-1]
    runs = runs[runs["sweep_id"] == sweep_id].reset_index(drop=True)
    if runs.empty:
        raise ValueError(f"The manifest has no sweep '{sweep_id}'.")
    return runs


def load_trace(path: str | Path) -> pd.DataFrame:
    """Reads an original trace exported by mock-feed or recorded by the agent (.csv or .csv.gz):
    columns metric (code), timestamp, value."""
    path = Path(path)
    if not path.is_absolute():
        path = RESULTS_DIR / path
    trace = pd.read_csv(path)
    trace["metric"] = trace["metric"].map(METRIC_CODES)
    return trace


def agent_dll(configuration: str = "Debug") -> Path:
    """The built agent, which runs mock-feed and replay."""
    return REPO_ROOT / "src" / "Monitoring.Agent" / "bin" / configuration / "net10.0" / "Monitoring.Agent.dll"


def save_table(table: pd.DataFrame, name: str) -> None:
    TABLES_DIR.mkdir(parents=True, exist_ok=True)
    table.to_csv(TABLES_DIR / f"{name}.csv", index=False)

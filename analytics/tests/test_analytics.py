"""Checks of the analysis code on synthetic data. No database and no backend are needed.

Run from the repository root: python -m unittest discover -s analytics/tests
"""

from __future__ import annotations

import argparse
import math
import sys
import unittest
from pathlib import Path

import matplotlib

matplotlib.use("Agg")
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import matplotlib.pyplot as plt  # noqa: E402
import numpy as np  # noqa: E402
import pandas as pd  # noqa: E402

import metrics  # noqa: E402
import plots  # noqa: E402
import report  # noqa: E402
import run_sweep  # noqa: E402
from common import METRICS, run_name  # noqa: E402

SWEEP = "test"
SEEDS = [1, 2]
FLUSHES = [10, 30]
PERCENTS = [0.5, 1.0]
POINTS = 600


def synthetic_runs() -> pd.DataFrame:
    rows = [
        {
            "sweep_id": SWEEP,
            "run_name": run_name(SWEEP, r.filter, r.epsilon_percent, r.flush_seconds, r.seed),
            "filter": r.filter,
            "epsilon_percent": r.epsilon_percent,
            "flush_seconds": r.flush_seconds,
            "seed": r.seed,
            "duration_seconds": POINTS,
            "start": 0,
            "trace_file": f"trace-{r.seed}.csv",
        }
        for r in run_sweep.plan(SEEDS, FLUSHES, PERCENTS)
    ]
    return pd.DataFrame(rows)


def synthetic_counters(runs: pd.DataFrame) -> tuple[pd.DataFrame, pd.DataFrame, pd.DataFrame]:
    """Rows shaped like the output of the three aggregate queries, with plausible numbers."""
    x_rows, body_rows, sample_rows = [], [], []
    for run in runs.itertuples():
        sections = POINTS // run.flush_seconds
        keep = 1.0 if run.filter == "gorilla" else {"swing": 0.2, "deadband": 0.3}[run.filter] / run.epsilon_percent
        payload = 0.0
        for index, metric in enumerate(METRICS):
            knots = max(sections, int(POINTS * keep / (index + 1)))
            stream = int(knots * 6.0) + sections * 10
            share = stream + 13 * sections + 37 / len(METRICS) * sections
            raw_share = 16 * POINTS + 13 * sections + 37 / len(METRICS) * sections
            payload += share
            x_rows.append({
                "run_name": run.run_name, "filter": run.filter, "metric": metric,
                "epsilon": 0.0 if run.filter == "gorilla" else 0.1 * run.epsilon_percent * run.seed,
                "raw_points": POINTS, "knots": knots + 2, "anchors": 1, "sections": sections,
                "stream_bytes": stream, "section_bytes": stream + 13 * sections, "body_share_bytes": share,
                "baseline_raw_points": POINTS, "baseline_stream_bytes": 16 * POINTS,
                "baseline_section_bytes": 16 * POINTS + 13 * sections, "baseline_body_share_bytes": raw_share,
                "level2_bytes": 16 * POINTS,
                "x_streams_percent": (1 - stream / (16 * POINTS)) * 100,
                "x_sections_percent": (1 - (stream + 13 * sections) / (16 * POINTS + 13 * sections)) * 100,
                "x_full_body_percent": (1 - share / raw_share) * 100,
            })
            sample_rows.append({"run_name": run.run_name, "role": run.filter, "metric": metric, "samples": POINTS,
                                "knot_samples": knots, "interpolated_samples": POINTS - knots})
        raw_payload = len(METRICS) * (16 * POINTS + 13 * sections) + 37 * sections
        body_rows.append({"run_name": run.run_name, "filter": run.filter, "batches": sections, "payload_bytes": payload,
                          "heartbeat_batches": 0, "heartbeat_bytes": 0, "raw_batches": sections,
                          "raw_payload_bytes": raw_payload, "x_full_body_percent": (1 - payload / raw_payload) * 100})
    return pd.DataFrame(x_rows), pd.DataFrame(body_rows), pd.DataFrame(sample_rows)


def synthetic_trace(seed: int) -> pd.DataFrame:
    rng = np.random.default_rng(seed)
    frames = [
        pd.DataFrame({"metric": metric, "timestamp": np.arange(POINTS), "value": 50 + rng.normal(0, 5, POINTS)})
        for metric in METRICS
    ]
    return pd.concat(frames, ignore_index=True)


class ErrorMetricsTests(unittest.TestCase):
    def test_known_errors(self) -> None:
        original = pd.DataFrame({"timestamp": [0, 1, 2, 3], "value": [10.0, 20.0, 30.0, 50.0]})
        stored = pd.DataFrame({"timestamp": [0, 1, 2, 3], "value": [10.0, 21.0, 28.0, 50.0]})
        result = metrics.error_metrics(original, stored)
        self.assertEqual((result["samples"], result["missing"], result["extra"]), (4, 0, 0))
        self.assertEqual(result["y_max"], 2.0)
        self.assertEqual(result["value_range"], 40.0)
        self.assertEqual(result["y_norm_percent"], 5.0)
        self.assertAlmostEqual(result["mae"], 0.75)
        self.assertAlmostEqual(result["rmse"], math.sqrt(1.25))

    def test_missing_and_extra_timestamps_are_counted_and_left_out_of_the_error(self) -> None:
        original = pd.DataFrame({"timestamp": [0, 1, 2], "value": [1.0, 2.0, 3.0]})
        stored = pd.DataFrame({"timestamp": [0, 2, 5], "value": [1.0, 3.5, 99.0]})
        result = metrics.error_metrics(original, stored)
        self.assertEqual((result["missing"], result["extra"]), (1, 1))
        self.assertEqual(result["y_max"], 0.5)

    def test_flat_trace_has_no_normalized_error(self) -> None:
        flat = pd.DataFrame({"timestamp": [0, 1], "value": [7.0, 7.0]})
        result = metrics.error_metrics(flat, flat)
        self.assertEqual(result["y_max"], 0.0)
        self.assertTrue(math.isnan(result["y_norm_percent"]))

    def test_json_baseline_counts_objects_commas_and_brackets(self) -> None:
        trace = pd.DataFrame({"metric": "cpu.usage", "timestamp": [1760000000, 1760000001], "value": [45.2, 7.0]})
        expected = len('[{"t":1760000000,"v":45.2},{"t":1760000001,"v":7}]') / 2
        self.assertEqual(metrics.json_bytes_per_point(trace)["cpu.usage"], expected)


class ReconstructionTests(unittest.TestCase):
    knots = pd.DataFrame({"timestamp": [0, 4, 6], "value": [0.0, 8.0, 2.0]})

    def test_swing_and_pass_through_interpolate_linearly(self) -> None:
        for name in ("swing", "gorilla"):
            values = metrics.reconstruct(self.knots, name, np.array([0, 1, 3, 4, 5, 6]))
            np.testing.assert_array_equal(values, [0.0, 2.0, 6.0, 8.0, 5.0, 2.0])

    def test_deadband_holds_the_previous_knot(self) -> None:
        values = metrics.reconstruct(self.knots, "deadband", np.array([0, 1, 3, 4, 5, 6]))
        np.testing.assert_array_equal(values, [0.0, 0.0, 0.0, 8.0, 8.0, 2.0])

    def test_rule_deviation_is_zero_for_a_signal_that_follows_the_rule(self) -> None:
        stored = pd.DataFrame({"timestamp": [0, 1, 2, 3, 4], "value": [0.0, 2.0, 4.0, 6.0, 8.0], "kind": [1, 0, 0, 0, 1]})
        self.assertEqual(metrics.rule_deviation(stored, "swing"), 0.0)
        self.assertEqual(metrics.rule_deviation(stored, "deadband"), 6.0)

    def test_rule_deviation_is_zero_without_reconstructed_points(self) -> None:
        stored = pd.DataFrame({"timestamp": [0, 1], "value": [1.0, 5.0], "kind": [1, 1]})
        self.assertEqual(metrics.rule_deviation(stored, "gorilla"), 0.0)


class TableTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.runs = synthetic_runs()
        x, body, cls.samples = synthetic_counters(cls.runs)
        report.check_counters(cls.runs, x, body)
        cls.x = x.merge(cls.runs[report.RUN_COLUMNS], on="run_name")
        cls.body = body.merge(cls.runs[report.RUN_COLUMNS], on="run_name")
        traces = {f"trace-{seed}.csv": synthetic_trace(seed) for seed in SEEDS}
        epsilon = cls.x.set_index(["run_name", "metric"])["epsilon"]

        def load_samples(host: str) -> pd.DataFrame:
            run = cls.runs[cls.runs["run_name"] == host.rsplit("-", 1)[0]].iloc[0]
            stored = traces[run["trace_file"]].copy()
            stored["kind"] = 1
            if not host.endswith("-raw") and run["filter"] != "gorilla":
                # Every stored point off by 90 % of epsilon, the knots included.
                stored["value"] += 0.9 * stored["metric"].map(lambda m: epsilon[(run["run_name"], m)])
            return stored

        cls.y = report.compute_errors(cls.runs, cls.x, load_samples, traces.__getitem__)

    def test_errors_cover_both_hosts_of_every_run_and_every_metric(self) -> None:
        self.assertEqual(len(self.y), 2 * len(self.runs) * len(METRICS))
        self.assertTrue((self.y.loc[self.y["role"] == "raw", "y_max"] == 0).all())
        lossy = self.y[self.y["role"].isin(["swing", "deadband"])]
        np.testing.assert_allclose(lossy["y_max_over_epsilon"], 0.9)
        self.assertTrue((self.y["missing"] == 0).all())

    def test_check_counters_rejects_shares_that_do_not_add_up_to_the_body(self) -> None:
        x, body, _ = synthetic_counters(self.runs)
        body.loc[0, "payload_bytes"] += 1
        with self.assertRaises(ValueError):
            report.check_counters(self.runs, x, body)

    def test_bound_violations_flags_only_errors_above_epsilon(self) -> None:
        self.assertTrue(metrics.bound_violations(self.y).empty)
        broken = self.y.copy()
        row = broken.index[broken["role"] == "deadband"][0]
        broken.loc[row, "y_max"] = broken.loc[row, "epsilon"] * 1.01
        self.assertEqual(list(metrics.bound_violations(broken).index), [row])

    def test_error_table_judges_the_bound_per_seed(self) -> None:
        errors = metrics.error_table(self.y, 30)
        row = errors[(errors["metric"] == "cpu.usage") & (errors["filter"] == "swing") & (errors["epsilon_percent"] == 1.0)].iloc[0]
        # Seed 2 has twice the epsilon of seed 1: its Y_max is above seed 1's epsilon, yet no seed breaks its bound.
        self.assertGreater(row["y_max"], row["epsilon_min"])
        self.assertLessEqual(row["y_max"], row["epsilon_max"])
        self.assertAlmostEqual(row["y_max_over_epsilon"], 0.9)
        self.assertNotIn("epsilon", errors.columns)

    def test_tradeoff_has_one_row_per_metric_filter_and_epsilon(self) -> None:
        tradeoff = metrics.tradeoff_table(self.x, 30)
        self.assertEqual(len(tradeoff), len(METRICS) * (2 * len(PERCENTS) + 1))
        self.assertTrue((tradeoff["seeds"] == len(SEEDS)).all())
        self.assertTrue((tradeoff["x_streams_min"] <= tradeoff["x_streams"]).all())
        self.assertEqual(list(tradeoff["metric"].unique()), METRICS)

    def test_hypothesis_table_lists_the_range_of_every_metric(self) -> None:
        table = metrics.hypothesis_table(metrics.tradeoff_table(self.x, 30))
        self.assertEqual(list(table["metric"]), METRICS)
        self.assertEqual(table.loc[table["metric"] == "mem.used", "hypothesis"].iloc[0], "50-80 %")
        self.assertIn("X at 1 %", table.columns)
        self.assertEqual(
            [metrics.hypothesis_verdict(v, "cpu.usage") for v in (20, 40, 60)], ["below", "within", "above"]
        )

    def test_stage_table_orders_the_levels(self) -> None:
        json_bytes = pd.Series(30.0, index=METRICS)
        table = metrics.stage_table(self.x, json_bytes, 30, 1.0)
        self.assertEqual(list(table.columns[1:4]), ["json (level 1)", "raw (level 2)", "gorilla (level 3)"])
        self.assertTrue((table["swing + gorilla"] < table["raw (level 2)"]).all())
        self.assertFalse(table.isna().any().any())

    def test_flush_table_shows_the_envelope_share_falling_with_a_longer_flush(self) -> None:
        table = metrics.flush_table(self.x, self.body, 1.0).set_index(["filter", "flush_seconds"])
        self.assertEqual(len(table), 3 * len(FLUSHES))
        self.assertGreater(table.loc[("swing", 10), "envelope_percent"], table.loc[("swing", 30), "envelope_percent"])
        self.assertTrue((table["x_full_body"] < table["x_streams"]).all())

    def test_knot_table_counts_markers_as_knots_that_are_not_stored_twice(self) -> None:
        table = metrics.knot_table(self.x, self.samples, 30)
        self.assertTrue((table["markers"] == 2).all())

    def test_results_log_has_a_row_per_metric_and_filter_and_a_total_per_filter(self) -> None:
        log = metrics.results_log_markdown(self.x, self.body, self.y, 30, 1.0, "2026-10-16", "mock")
        lines = log.strip().splitlines()
        self.assertEqual(len(lines), 2 + len(METRICS) * 3 + 3)
        self.assertTrue(all(line.count("|") == 12 for line in lines))
        self.assertIn("| cpu.usage | swing | 0.1 to 0.2 (1 % of range) |", log)
        self.assertIn("| net.tx | gorilla | 0 |", log)
        self.assertIn("max Y_max/epsilon 0.900, hypothesis", log)
        self.assertIn("| all 5 series | swing |", log)

    def test_figures_render(self) -> None:
        tables = report.build_tables(self.runs, self.x, self.body, self.samples, self.y,
                                     pd.Series(30.0, index=METRICS), 1.0, 30)
        for figure in report.build_figures(tables, 1.0, 30).values():
            figure.canvas.draw()
            self.assertGreater(len(figure.axes), 1)
            plt.close(figure)


class SweepPlanTests(unittest.TestCase):
    def test_default_grid_has_99_runs_with_gorilla_first_for_every_seed(self) -> None:
        runs = run_sweep.plan([42, 43, 44], [10, 20, 30], [0.1, 0.5, 1, 2, 5])
        self.assertEqual(len(runs), 99)
        self.assertEqual(sum(r.filter == "gorilla" for r in runs), 9)
        self.assertEqual(runs[0].filter, "gorilla")
        self.assertEqual(len({(r.filter, r.epsilon_percent, r.flush_seconds, r.seed) for r in runs}), 99)

    def test_run_name_carries_the_configuration(self) -> None:
        self.assertEqual(run_name("s1", "swing", 0.5, 30, 42), "sweep-s1-swing-p0.5-f30-s42")
        self.assertEqual(run_name("s1", "gorilla", 0.0, 10, 7), "sweep-s1-gorilla-p0-f10-s7")

    def test_epsilon_is_a_float32_share_of_the_range(self) -> None:
        trace = pd.DataFrame({
            "metric": ["cpu.usage", "cpu.usage", "mem.used", "mem.used", "disk.used", "disk.used",
                       "net.rx", "net.rx", "net.tx", "net.tx"],
            "value": [10.0, 90.0, 40.0, 41.0, 62.0, 62.5, 0.0, 4e6, 0.0, 3e6],
        })
        epsilon = run_sweep.epsilons(trace, 1.0)
        self.assertEqual(epsilon["cpu.usage"], float(np.float32(0.8)))
        self.assertEqual(epsilon["mem.used"], float(np.float32(0.01)))
        self.assertEqual(epsilon["net"], 30000.0)

    def test_feed_command_names_the_run_and_passes_every_epsilon(self) -> None:
        arguments = argparse.Namespace(server="http://localhost:5103", duration=600, start=0)
        run = run_sweep.Run("swing", 0.5, 30, 42)
        epsilon = {"cpu.usage": 0.25, "mem.used": 0.1, "disk.used": 0.005, "net": 1000.0}
        command = run_sweep.feed_command(run, "sweep-x-swing-p0.5-f30-s42", arguments, epsilon)
        self.assertEqual(command[command.index("--name") + 1], "sweep-x-swing-p0.5-f30-s42")
        self.assertEqual(command[command.index("--filter") + 1], "swing")
        self.assertEqual(command[command.index("--epsilon-disk") + 1], "0.005")
        self.assertNotIn("--host-id", command)
        gorilla = run_sweep.feed_command(run_sweep.Run("gorilla", 0.0, 30, 42), "n", arguments, None)
        self.assertNotIn("--epsilon-cpu", gorilla)


if __name__ == "__main__":
    unittest.main()

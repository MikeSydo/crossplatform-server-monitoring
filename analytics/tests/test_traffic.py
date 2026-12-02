"""Checks of the traffic analysis code on synthetic data. No database, backend, or agent build is needed.

Run from the repository root: python -m unittest discover -s analytics/tests
"""

from __future__ import annotations

import csv
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

import matplotlib

matplotlib.use("Agg")
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tests" / "e2e"))

import matplotlib.pyplot as plt  # noqa: E402
import numpy as np  # noqa: E402
import pandas as pd  # noqa: E402

import live_report  # noqa: E402
import load_profile  # noqa: E402
import traffic  # noqa: E402
import traffic_plots  # noqa: E402
import replay_sweep  # noqa: E402

METRICS2 = ["cpu.usage", "net.rx"]


def replay_rows(trace: str, scale: float = 1.0, error: float = 0.4, epsilon: float = 0.5) -> list[dict]:
    """One trace of 1000 points per metric: raw, gorilla, and swing at 1 % with plausible counters."""
    rows = []
    configs = [("raw", np.nan, 0.0, 16_000, 1000 * 16 * 2 + 0), ("gorilla", np.nan, 0.0, 6_000, 0), ("swing", 1.0, epsilon, 2_000, 0)]
    bodies = {"raw": 33_000 * scale, "gorilla": 13_000 * scale, "swing": 5_000 * scale}
    for name, percent, eps, stream, _ in configs:
        for metric in METRICS2:
            rows.append({
                "trace": trace, "filter": name, "flush_seconds": 30, "epsilon_percent": percent, "metric": metric,
                "epsilon": eps, "raw_points": 1000, "knots": 1000 if name != "swing" else 200, "anchors": 0,
                "sections": 34, "stream_bytes": stream * scale, "batches": 34, "body_bytes": bodies[name],
                "json_bytes": 30_000, "error_max": error if name == "swing" else 0.0, "error_sum": 100.0 if name == "swing" else 0.0,
                "error_sum_squares": 20.0 if name == "swing" else 0.0, "compared": 1000, "missing": 0, "extra": 0,
                "value_min": 0.0, "value_max": 50.0, "first_ts": 0, "last_ts": 999,
            })
    return rows


class TrafficTests(unittest.TestCase):
    def setUp(self) -> None:
        self.replay = pd.DataFrame(replay_rows("a") + replay_rows("b")).assign(profile="idle")

    def test_old_replays_without_the_filled_column_still_load(self) -> None:
        series, _ = traffic.summarize(self.replay, ["profile"])
        self.assertTrue((series["filled"] == 0).all())

    def test_settings_name_the_epsilon_mode(self) -> None:
        self.assertEqual(traffic.setting_label("raw", np.nan), "-")
        self.assertEqual(traffic.setting_label("swing", 1.0), "1%")
        self.assertEqual(traffic.setting_label("swing", 0.5), "0.5%")
        self.assertEqual(traffic.setting_label("deadband", np.nan), "abs")

    def test_traces_of_a_group_are_added_up_before_x_is_derived(self) -> None:
        series, configs = traffic.summarize(self.replay, ["profile"])
        swing = configs[configs["filter"] == "swing"].iloc[0]
        self.assertEqual(swing["body_bytes"], 10_000)
        self.assertEqual(swing["raw_body_bytes"], 66_000)
        self.assertAlmostEqual(swing["x_full_body"], (1 - 10_000 / 66_000) * 100)
        self.assertEqual(swing["seconds"], 2000)
        self.assertAlmostEqual(swing["bytes_per_day"], 10_000 / 2000 * 86_400)
        cpu = series[(series["filter"] == "swing") & (series["metric"] == "cpu.usage")].iloc[0]
        self.assertEqual(cpu["raw_points"], 2000)
        self.assertAlmostEqual(cpu["x_streams"], (1 - 4000 / (16 * 2000)) * 100)
        self.assertAlmostEqual(cpu["mae"], 200 / 2000)
        self.assertAlmostEqual(cpu["rmse"], np.sqrt(40 / 2000))
        self.assertAlmostEqual(cpu["y_norm_percent"], 0.4 / 50 * 100)
        self.assertTrue(cpu["bound_ok"])

    def test_metric_shares_add_up_to_the_body_bytes_of_raw(self) -> None:
        series, _ = traffic.summarize(self.replay, ["profile"])
        raw = series[series["filter"] == "raw"]
        # Sections plus the header split over the sections: 2 x (16000 + 34 x 13) + 34 x 37 per trace.
        self.assertAlmostEqual(raw["body_share_bytes"].sum(), 2 * (2 * (16_000 + 34 * 13) + 34 * 37))

    def test_a_series_above_epsilon_is_a_violation(self) -> None:
        replay = pd.DataFrame(replay_rows("a", error=0.6, epsilon=0.5)).assign(profile="load")
        series, configs = traffic.summarize(replay, ["profile"])
        self.assertEqual(len(traffic.violations(series)), 2)
        self.assertFalse(configs[configs["filter"] == "swing"]["bound_ok"].iloc[0])

    def test_levels_cover_json_raw_gorilla_and_swing(self) -> None:
        _, configs = traffic.summarize(self.replay, ["profile"])
        levels = traffic.levels_table(configs, ["profile"], 30, "1%")
        self.assertEqual(list(levels["filter"]), ["json", "raw", "gorilla", "swing"])
        self.assertAlmostEqual(levels.loc[levels["filter"] == "raw", "x_vs_level2"].iloc[0], 0)
        fleet = traffic.fleet_table(levels, ["profile"], 1000)
        self.assertAlmostEqual(fleet["gb_per_month"].iloc[1], levels["bytes_per_day"].iloc[1] * 1000 / 1e9 * 30)

    def test_results_log_has_a_row_per_metric_and_filter_and_a_total(self) -> None:
        series, configs = traffic.summarize(self.replay, ["profile"])
        text = traffic.results_log_markdown(series, configs, ["profile"], {("idle",): "mock idle"}, 30, "1%", "2026-12-02", "dataset")
        lines = text.strip().splitlines()
        self.assertEqual(len(lines), 2 + 2 * 2 + 2)
        self.assertTrue(all(line.count("|") == 12 for line in lines))
        self.assertIn("| dataset | mock idle |", lines[2])

    def test_figures_render(self) -> None:
        series, configs = traffic.summarize(self.replay, ["profile"])
        levels = traffic.levels_table(configs, ["profile"], 30, "1%")
        for figure in (traffic_plots.plot_levels(levels, ["profile"], "t"),
                       traffic_plots.plot_tradeoff(traffic.tradeoff_table(series, 30), series[series["filter"] == "gorilla"], "t"),
                       traffic_plots.plot_flush(traffic.flush_table(configs, "1%"), ["profile"], "t")):
            plt.close(figure)


class ReplaySweepTests(unittest.TestCase):
    def test_trace_names_follow_mock_feed(self) -> None:
        self.assertEqual(replay_sweep.trace_name("mixed", 42, 1760000000, 3600), "mock-seed42-start1760000000-3600s.csv")
        self.assertEqual(replay_sweep.trace_name("idle", 42, 1760000000, 86400), "mock-idle-seed42-start1760000000-86400s.csv")

    def test_replay_command_passes_the_grid_and_absolute_epsilons(self) -> None:
        command = replay_sweep.replay_command(Path("agent.dll"), Path("t.csv"), Path("o.csv"), ["raw", "swing"], [10, 30], [0.5, 1],
                                              start=5, absolute={"cpu": 1.0, "mem": 1.0, "disk": 1.0, "net": 50000.0})
        self.assertEqual(command[command.index("--filters") + 1], "raw,swing")
        self.assertEqual(command[command.index("--flush") + 1], "10,30")
        self.assertEqual(command[command.index("--epsilon-percents") + 1], "0.5,1")
        self.assertEqual(command[command.index("--epsilon-net") + 1], "50000")
        self.assertEqual(command[command.index("--start") + 1], "5")

    def test_manifest_counts_points_and_hashes_the_file(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            trace = Path(directory) / "mock-idle-seed1-start0-2s.csv"
            trace.write_text("metric,timestamp,value\n1,0,1.5\n1,1,2\n", encoding="utf-8")
            data = replay_sweep.manifest("idle", 1, 0, 2, trace)
            self.assertEqual(data["points"], 2)
            self.assertEqual(data["sha256"], replay_sweep.sha256(trace))
            self.assertEqual(len(data["sha256"]), 64)


class LiveReportTests(unittest.TestCase):
    def test_measured_x_uses_per_second_rates(self) -> None:
        rows = pd.DataFrame([
            {"os": "linux", "profile": "idle", "segment": 1, "raw_seconds": 1000, "swing_seconds": 1000, "raw_payload_bytes": 16_000,
             "swing_payload_bytes": 2_000, "raw_heartbeat_bytes": 0, "swing_heartbeat_bytes": 37},
            {"os": "linux", "profile": "idle", "segment": 3, "raw_seconds": 1000, "swing_seconds": 1000, "raw_payload_bytes": 16_000,
             "swing_payload_bytes": 2_000, "raw_heartbeat_bytes": 0, "swing_heartbeat_bytes": 0},
        ])
        table = live_report.measured_table(rows)
        self.assertEqual(table["segments"].iloc[0], 2)
        self.assertAlmostEqual(table["x_measured"].iloc[0], 87.5)
        self.assertAlmostEqual(table["raw_bytes_per_day"].iloc[0], 16 * 86_400)

    def test_measured_y_combines_segments_and_checks_the_bound(self) -> None:
        errors = pd.DataFrame([
            {"os": "linux", "profile": "load", "metric": "cpu.usage", "epsilon": 1.0, "samples": 100, "missing": 0, "extra": 0,
             "y_max": 0.9, "mae": 0.2, "rmse": 0.3, "value_range": 80.0, "filled": 1},
            {"os": "linux", "profile": "load", "metric": "cpu.usage", "epsilon": 1.0, "samples": 300, "missing": 0, "extra": 0,
             "y_max": 1.2, "mae": 0.4, "rmse": 0.5, "value_range": 90.0, "filled": 0},
        ])
        table = live_report.measured_y_table(errors)
        self.assertAlmostEqual(table["mae"].iloc[0], (20 + 120) / 400)
        self.assertAlmostEqual(table["y_norm_percent"].iloc[0], 1.2 / 90 * 100)
        self.assertFalse(table["bound_ok"].iloc[0])
        self.assertEqual(table["filled"].iloc[0], 1)

    def test_a_reconstructed_second_inside_a_missed_tick_is_filled_not_extra(self) -> None:
        trace = pd.Series([10, 11, 13, 14, 20])
        # 12 lies in a missed tick (11 and 13 are 2 s apart); 17 lies in a gap (14 to 20); 25 is after the trace.
        stored = pd.Series([10, 11, 12, 13, 14, 17, 20, 25])
        self.assertEqual(live_report.split_unmatched(trace, stored), (2, 1))


class LoadProfileTests(unittest.TestCase):
    def test_schedule_is_seeded_and_covers_the_segment(self) -> None:
        first = load_profile.schedule(7, 5 * 3600)
        self.assertEqual(first, load_profile.schedule(7, 5 * 3600))
        self.assertNotEqual(first, load_profile.schedule(8, 5 * 3600))
        self.assertEqual(sum(p.seconds for p in first), 5 * 3600)
        self.assertTrue({p.activity for p in first} <= {*load_profile.ACTIVITIES, "pause"})
        self.assertTrue(all(p.seconds <= 900 for p in first))

    def test_short_segment_still_sees_several_kinds_of_load(self) -> None:
        plan = load_profile.schedule(44, 600)
        work = [a for a in plan if a.activity != "pause"]
        self.assertEqual(sum(a.seconds for a in plan), 600)
        self.assertGreaterEqual(len({a.activity for a in work}), 3)
        self.assertTrue(all(a.seconds <= 100 for a in work))

    def test_full_segment_schedule_keeps_activities_of_2_to_15_minutes(self) -> None:
        work = [a for a in load_profile.schedule(7, 290 * 60) if a.activity != "pause"]
        self.assertTrue(all(120 <= a.seconds <= 900 for a in work[:-1]))
        self.assertNotIn("upload", {a.activity for a in work})

    def test_idle_run_writes_one_activity(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            activities = Path(directory) / "activities.csv"
            subprocess.run([sys.executable, str(Path(load_profile.__file__)), "--profile", "idle", "--minutes", "0.02",
                            "--activities", str(activities)], check=True, capture_output=True)
            with open(activities, newline="", encoding="utf-8") as handle:
                rows = list(csv.DictReader(handle))
            self.assertEqual([row["activity"] for row in rows], ["idle"])


if __name__ == "__main__":
    unittest.main()

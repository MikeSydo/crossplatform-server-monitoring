"""Checks the samples the backend stored for one agent against the agent's own raw trace (task 2.12).

Usage:
    compare_agent_trace.py TRACE_CSV SAMPLES_CSV EPSILONS_CSV [--require-kinds 1,2,3,4,5] [--min-covered N]

TRACE_CSV is the agent trace (metric,timestamp,value). SAMPLES_CSV and EPSILONS_CSV are the outputs of
agent_samples.sql and agent_epsilons.sql. Samples after the last stored point of a series belong to the
open segment that has not been sent yet and are not compared.

Exit code 1 when a stored point is missing or extra, Y_max exceeds epsilon, a required metric kind has
no samples, or fewer than N samples of a kind could be compared.
"""
import argparse
import csv
import sys

# Float rounding between the filter and the reconstruction, far below any epsilon in use.
RELATIVE_TOLERANCE = 1e-9


def read_points(path, value_column="value"):
    points = {}
    with open(path, newline="") as f:
        for row in csv.DictReader(f):
            points[(int(row["metric"]), int(row["timestamp"]))] = float(row[value_column])
    return points


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("trace")
    parser.add_argument("samples")
    parser.add_argument("epsilons")
    parser.add_argument("--require-kinds", default="1,2,3,4,5")
    parser.add_argument("--min-covered", type=int, default=300)
    arguments = parser.parse_args()

    trace = read_points(arguments.trace)
    stored = read_points(arguments.samples)
    epsilons = {}
    anchors = {}
    with open(arguments.epsilons, newline="") as f:
        for row in csv.DictReader(f):
            epsilons[int(row["metric"])] = float(row["epsilon"])
            anchors[int(row["metric"])] = int(row["anchors"])

    required = {int(kind) for kind in arguments.require_kinds.split(",") if kind}
    kinds = sorted({metric for metric, _ in trace} | {metric for metric, _ in stored} | required)
    failed = False
    for metric in kinds:
        raw = sorted(ts for m, ts in trace if m == metric)
        stored_times = sorted(ts for m, ts in stored if m == metric)
        if not stored_times:
            print(f"metric {metric}: no stored samples ({len(raw)} in the trace)")
            failed |= metric in required
            continue

        last = stored_times[-1]
        covered = [ts for ts in raw if ts <= last]
        missing = [ts for ts in covered if (metric, ts) not in stored]
        extra = [ts for ts in stored_times if (metric, ts) not in trace]
        epsilon = epsilons.get(metric, 0.0)
        worst = 0.0
        violations = 0
        for ts in covered:
            if (metric, ts) in stored:
                expected = trace[(metric, ts)]
                error = abs(expected - stored[(metric, ts)])
                worst = max(worst, error)
                violations += error > epsilon + RELATIVE_TOLERANCE * max(1.0, abs(expected))

        ok = not missing and not extra and violations == 0 and len(covered) >= arguments.min_covered
        failed |= not ok
        print(f"metric {metric}: trace {len(raw)}, compared {len(covered)}, missing {len(missing)}, extra {len(extra)}, "
              f"anchors {anchors.get(metric, 0)}, Y_max {worst:.6g}, epsilon {epsilon:.6g}, {'OK' if ok else 'FAIL'}")

    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

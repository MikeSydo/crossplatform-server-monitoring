"""Host load for the live runs (decision A41). Standard library only, same behavior on Linux and Windows.

The script runs for --minutes and is the timer of one live segment:
- idle: it only waits, so the agents see the host at rest (the backend and database still run beside them);
- load: it runs a seeded schedule of activities with pauses between them: CPU work on a varying share of the
  cores, memory growth and release, disk writes and cleanup on the system volume, and HTTP downloads at a
  limited rate. The default source is the Microsoft CDN that serves .NET (GitHub-hosted runners reach it;
  speed-test endpoints refuse data-center addresses). There is no upload: sending gigabytes of random data to
  someone else's service is not acceptable, and net.tx still moves with the acknowledgements of each download.

Every activity is written to --activities as start_ts,end_ts,activity,intensity, so the analysis can tell the parts
of a segment apart. A failing network endpoint is logged and skipped; it never stops the segment.
"""

from __future__ import annotations

import argparse
import csv
import ctypes
import multiprocessing
import os
import random
import shutil
import sys
import threading
import time
import urllib.parse
import urllib.request
from dataclasses import dataclass
from pathlib import Path

CHUNK = 64 * 1024 * 1024
ACTIVITIES = ["cpu", "memory", "disk", "download", "combined"]
DEFAULT_DOWNLOAD_URL = "https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.400/dotnet-sdk-10.0.400-linux-x64.tar.gz"
# Download rate at intensity 1. A modest, varying rate is enough for the agent to see transfers, and it keeps
# the load on the public CDN small.
DOWNLOAD_BYTES_PER_SECOND = 5 * 1024 * 1024
# Some endpoints refuse the default Python-urllib agent. A generic name identifies nothing about the host or the user.
HEADERS = {"User-Agent": "load-profile/1.0"}


@dataclass(frozen=True)
class Activity:
    activity: str
    seconds: int
    intensity: float


def log(message: str) -> None:
    print(f"{time.strftime('%H:%M:%S')} {message}", flush=True)


def total_memory_bytes() -> int:
    if sys.platform == "win32":
        class MemoryStatus(ctypes.Structure):
            _fields_ = [
                ("length", ctypes.c_ulong), ("load", ctypes.c_ulong), ("total_physical", ctypes.c_ulonglong),
                ("available_physical", ctypes.c_ulonglong), ("total_page", ctypes.c_ulonglong),
                ("available_page", ctypes.c_ulonglong), ("total_virtual", ctypes.c_ulonglong),
                ("available_virtual", ctypes.c_ulonglong), ("available_extended", ctypes.c_ulonglong),
            ]

        status = MemoryStatus()
        status.length = ctypes.sizeof(MemoryStatus)
        ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status))
        return int(status.total_physical)
    return os.sysconf("SC_PAGE_SIZE") * os.sysconf("SC_PHYS_PAGES")


def default_work_dir() -> Path:
    # The agent measures disk.used on the system volume, so the files must land there.
    if sys.platform == "win32":
        return Path(os.environ.get("SystemDrive", "C:") + "\\") / "load-profile"
    return Path("/var/tmp/load-profile")


def schedule(seed: int, seconds: int) -> list[Activity]:
    """Activities of 2 to 15 minutes with pauses of 0.5 to 2 minutes, until the segment is covered. A short
    segment (a smoke run) gets shorter activities, at most a sixth of it, so it still sees several kinds."""
    rng = random.Random(seed)
    longest = max(60, min(900, seconds // 6))
    longest_pause = max(15, min(120, seconds // 20))
    plan: list[Activity] = []
    covered = 0
    while covered < seconds:
        activity = rng.choice(ACTIVITIES)
        length = min(rng.randint(min(120, longest // 2), longest), seconds - covered)
        plan.append(Activity(activity, length, round(rng.uniform(0.3, 1.0), 2)))
        covered += length
        if covered < seconds:
            pause = min(rng.randint(min(30, longest_pause // 2), longest_pause), seconds - covered)
            plan.append(Activity("pause", pause, 0.0))
            covered += pause
    return plan


def burn(until: float, duty: float) -> None:
    """Busy loop with a duty cycle in 100 ms slots, so one core runs at about duty * 100 percent."""
    while time.time() < until:
        slot = time.time()
        while time.time() - slot < 0.1 * duty:
            pass
        rest = 0.1 * (1 - duty)
        if rest > 0:
            time.sleep(rest)


def cpu(seconds: int, intensity: float) -> list[multiprocessing.Process]:
    cores = os.cpu_count() or 1
    workers = max(1, round(cores * intensity))
    until = time.time() + seconds
    processes = [multiprocessing.Process(target=burn, args=(until, min(1.0, 0.5 + intensity / 2)), daemon=True)
                 for _ in range(workers)]
    for process in processes:
        process.start()
    return processes


def memory(seconds: int, intensity: float, stop: threading.Event) -> None:
    """Grows to intensity * 50 % of RAM over the first two thirds of the activity, holds, then releases."""
    target = int(total_memory_bytes() * 0.5 * intensity)
    blocks: list[bytearray] = []
    steps = max(1, target // CHUNK)
    grow_until = time.time() + seconds * 2 / 3
    for _ in range(steps):
        if stop.is_set():
            break
        # Multiplying a non-zero byte writes every page, so the memory is really committed.
        blocks.append(bytearray(b"\x01") * CHUNK)
        time.sleep(max(0.0, (grow_until - time.time()) / max(1, steps - len(blocks) + 1)))
    stop.wait(max(0.0, grow_until + seconds / 3 - time.time()))
    blocks.clear()


def disk(seconds: int, intensity: float, work_dir: Path, stop: threading.Event) -> None:
    """Writes up to intensity * 4 GiB (at most a quarter of the free space) during the activity, then deletes it."""
    work_dir.mkdir(parents=True, exist_ok=True)
    budget = min(int(4 * 1024 ** 3 * intensity), shutil.disk_usage(work_dir).free // 4)
    files = max(1, budget // CHUNK)
    pause = seconds * 0.8 / files
    block = os.urandom(1024 * 1024) * 64
    end = time.time() + seconds
    try:
        for index in range(files):
            if stop.is_set() or time.time() >= end:
                break
            with open(work_dir / f"block-{index}.bin", "wb") as handle:
                handle.write(block)
                handle.flush()
                os.fsync(handle.fileno())
            stop.wait(pause)
        stop.wait(max(0.0, end - time.time()))
    finally:
        shutil.rmtree(work_dir, ignore_errors=True)


def download(seconds: int, url: str, intensity: float, stop: threading.Event) -> None:
    """Reads the URL again and again, paced to intensity * DOWNLOAD_BYTES_PER_SECOND."""
    rate = DOWNLOAD_BYTES_PER_SECOND * intensity
    block = 64 * 1024
    end = time.time() + seconds
    started, received = time.time(), 0
    while time.time() < end and not stop.is_set():
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=30) as response:
                while time.time() < end and not stop.is_set():
                    data = response.read(block)
                    if not data:
                        break
                    received += len(data)
                    # Sleep until the bytes received so far match the target rate.
                    ahead = received / rate - (time.time() - started)
                    if ahead > 0:
                        stop.wait(ahead)
        except OSError as error:
            log(f"download failed: {error}")
            stop.wait(10)


def run_activity(activity: Activity, arguments: argparse.Namespace) -> None:
    stop = threading.Event()
    threads: list[threading.Thread] = []
    processes: list[multiprocessing.Process] = []

    def start(target, *args) -> None:
        thread = threading.Thread(target=target, args=args, daemon=True)
        thread.start()
        threads.append(thread)

    if activity.activity in ("cpu", "combined"):
        processes = cpu(activity.seconds, activity.intensity)
    if activity.activity in ("memory", "combined"):
        start(memory, activity.seconds, activity.intensity, stop)
    if activity.activity == "disk":
        start(disk, activity.seconds, activity.intensity, arguments.work_dir, stop)
    if activity.activity in ("download", "combined"):
        start(download, activity.seconds, arguments.download_url, activity.intensity, stop)

    end = time.time() + activity.seconds
    while time.time() < end:
        time.sleep(min(1.0, max(0.0, end - time.time())))
    stop.set()
    for thread in threads:
        thread.join(timeout=60)
    for process in processes:
        process.join(timeout=5)
        if process.is_alive():
            process.terminate()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--profile", choices=["idle", "load"], required=True)
    parser.add_argument("--minutes", type=float, required=True)
    parser.add_argument("--seed", type=int, default=42)
    parser.add_argument("--activities", type=Path, required=True, help="CSV of the activities that ran")
    parser.add_argument("--work-dir", type=Path, default=default_work_dir())
    parser.add_argument("--download-url", default=DEFAULT_DOWNLOAD_URL)
    arguments = parser.parse_args()

    if urllib.parse.urlparse(arguments.download_url).scheme not in ("http", "https"):
        parser.error(f"not an HTTP URL: {arguments.download_url}")

    seconds = int(arguments.minutes * 60)
    plan = [Activity("idle", seconds, 0.0)] if arguments.profile == "idle" else schedule(arguments.seed, seconds)
    arguments.activities.parent.mkdir(parents=True, exist_ok=True)
    with open(arguments.activities, "w", newline="", encoding="utf-8") as handle:
        writer = csv.writer(handle)
        writer.writerow(["start_ts", "end_ts", "activity", "intensity"])
        for activity in plan:
            started = int(time.time())
            log(f"{activity.activity} for {activity.seconds} s at {activity.intensity}")
            if activity.activity in ("idle", "pause"):
                time.sleep(activity.seconds)
            else:
                run_activity(activity, arguments)
            writer.writerow([started, int(time.time()), activity.activity, activity.intensity])
            handle.flush()
    return 0


if __name__ == "__main__":
    sys.exit(main())

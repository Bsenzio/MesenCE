"""Re-run failed full-benchmark rows with targeted capture profiles.

The first pass uses one fast deterministic profile. Rows that never reached a
visible scene get a menu/alternate exploration profile and a longer budget;
rows whose HD pass timed out under high concurrency are rerun at lower worker
count. Results are merged into the master fullbench-results.json by SHA-256.
"""
import argparse
import json
import os
import subprocess
import sys
import time


def load(path, fallback=None):
    try:
        with open(path, encoding="utf-8-sig") as f:
            return json.load(f)
    except Exception:
        return fallback


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=r"D:\MesenHighWork\validation-v09\fullbench-final")
    ap.add_argument("--python", default=sys.executable)
    ap.add_argument("--script", default=r"D:\MesenHigh\scripts\hdstudio_v09_fullbench.py")
    ap.add_argument("--workers", type=int, default=4)
    args = ap.parse_args()
    master = os.path.join(args.root, "fullbench-results.json")
    rows = load(master, []) or []
    groups = {"hd-inactive": [], "no-visible": [], "other": []}
    for row in rows:
        status = row.get("status", "")
        sha = (row.get("sha256") or "").lower()
        if not sha or status.startswith("verified"):
            continue
        if status == "failed-hd-pack-inactive":
            groups["hd-inactive"].append(sha)
        elif status in ("failed-no-visible-scene", "failed-no-observed-assets", "failed-exception"):
            groups["no-visible"].append(sha)
        else:
            groups["other"].append(sha)
    print(json.dumps({k: len(v) for k, v in groups.items()}), flush=True)
    plan = [
        ("hd-inactive", "default", "900", 1),
        ("no-visible", "menu;alt", "900;1800", 2),
    ]
    for name, profiles, budgets, passes in plan:
        hashes = groups[name]
        if not hashes:
            continue
        hash_file = os.path.join(args.root, "recover-%s-hashes.txt" % name)
        with open(hash_file, "w", encoding="utf-8") as f:
            f.write("\n".join(hashes) + "\n")
        for attempt in range(1, passes + 1):
            command = [args.python, args.script,
                       "--out-root=" + args.root,
                       "--hashes=" + hash_file,
                       "--merge-existing=" + master,
                       "--workers=" + str(args.workers),
                       "--assets=20",
                       "--budgets=" + budgets,
                       "--profiles=" + profiles]
            print("running", name, "pass", attempt, command, flush=True)
            code = subprocess.call(command)
            print("recovery", name, "pass", attempt, "exit", code, flush=True)
            if code != 0:
                break
            rows = load(master, []) or []
            remaining = [r for r in rows if (r.get("sha256") or "").lower() in set(hashes)
                         and not str(r.get("status", "")).startswith("verified")]
            if not remaining:
                break
    print("recovery queue processed", flush=True)


if __name__ == "__main__":
    main()

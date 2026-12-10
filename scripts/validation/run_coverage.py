"""Run coverage.py over the 40-game holdout (sample.csv), resumable. Prints one summary at the end.
usage: python run_coverage.py [--workers 3] [--frames 300,900,2100,3600,6000]"""
import csv, json, subprocess, sys, hashlib
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
H = Path(__file__).parent; OUT = H / "cov"; OUT.mkdir(exist_ok=True)
workers = int(sys.argv[sys.argv.index("--workers") + 1]) if "--workers" in sys.argv else 3
frames = sys.argv[sys.argv.index("--frames") + 1] if "--frames" in sys.argv else "300,900,2100,3600,6000"
rows = list(csv.DictReader(open(H / "sample.csv", encoding="utf-8")))

def run(r):
    rom = Path(r["rom"]); f = OUT / (hashlib.sha1(str(rom).encode()).hexdigest()[:10] + ".json")
    if not f.exists():
        subprocess.run([sys.executable, "-I", str(H / "coverage.py"), str(rom), str(f), "--frames", frames], capture_output=True, timeout=7200)
    try: d = json.loads(f.read_text("utf-8"))
    except Exception: d = {"rom": rom.name, "status": "error", "error": "no result", "frames": {}}
    d["chr"] = r["chr"]; return d

with ThreadPoolExecutor(workers) as ex: res = list(ex.map(run, rows))
ok = [d for d in res if d["status"] == "ok"]
lines = [f"coverage test | {len(ok)}/{len(res)} ROMs completed | frames {frames}"]
by = {}
for d in ok:
    for fr, v in d["frames"].items():
        if "covered_nonbackdrop" in v: by.setdefault(int(fr), []).append(v)
for fr in sorted(by):
    c = sorted(v["covered_nonbackdrop"] for v in by[fr]); i = [v["identity_equal"] for v in by[fr]]
    lines.append(f"frame {fr:5d}: n={len(c)} median covered {100*c[len(c)//2]:.1f}% | min {100*c[0]:.1f}% | games >=99%: {sum(x>=0.99 for x in c)} | identity==1.0: {sum(x==1.0 for x in i)}")
lines.append("lowest coverage (any frame):")
low = sorted(((v["covered_nonbackdrop"], d["rom"], fr) for d in ok for fr, v in d["frames"].items() if "covered_nonbackdrop" in v))[:10]
lines += [f"  {100*c:5.1f}%  {n}  frame {fr}" for c, n, fr in low]
lines.append("errors: " + "; ".join(f"{d['rom']}: {str(d.get('error'))[:60]}" for d in res if d["status"] != "ok"))
(H / "coverage-summary.txt").write_text("\n".join(lines) + "\n", "utf-8"); print("\n".join(lines))

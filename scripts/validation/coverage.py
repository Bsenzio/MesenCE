"""Colour-inversion coverage test (hypothesis H3).
usage: python coverage.py ROM OUT_JSON [--frames 300,900,1500,2100,3000,4500]

Idea: export the identity pack, invert the colours of every PNG sheet (alpha kept), and replay in stock Mesen.
Every on-screen pixel that is covered by a pack rule changes colour; a pixel that is still equal to stock was NOT
reached by the pack (an asset the discovery missed). Also checks that the unmodified identity pack equals stock.
Local only. Uses the CLI wrapper hds.py with a fresh MESEN_HOME."""
import json, os, shutil, subprocess, sys, tempfile, time
from collections import Counter
from pathlib import Path
import numpy as np
from PIL import Image

HDS = r"D:\MesenHighWork\tools\cli\hds.py"
PKG = os.environ.get("HDS_PACKAGE", r"D:\MesenHighWork\dist\RetroArcDoHDStudio-0.10.0-alpha")
rom = Path(sys.argv[1]); out_json = Path(sys.argv[2])
frames = [300, 900, 1500, 2100, 3000, 4500]
if "--frames" in sys.argv:
    frames = [int(x) for x in sys.argv[sys.argv.index("--frames") + 1].split(",")]
work = Path(tempfile.mkdtemp(prefix="cov-"))
env = dict(os.environ, MESEN_HOME=str(work / "home"), HDS_PACKAGE=PKG)

def hds(*a, timeout=1800):
    p = subprocess.run([sys.executable, HDS, *map(str, a)], capture_output=True, text=True, env=env, timeout=timeout)
    try: j = json.loads(p.stdout)
    except Exception: raise RuntimeError("hds %s: %s %s" % (a[0], p.stdout[-200:], p.stderr[-200:]))
    if p.returncode: raise RuntimeError("hds %s: %s" % (a[0], str(j)[:300]))
    return j

res = {"rom": rom.name, "frames": {}, "status": "ok"}
t0 = time.time()
try:
    hds("discover", rom)
    res["assets"] = len(hds("list", rom).get("assets", []))
    hds("build", rom)
    exp = work / "export"; hds("export", rom, exp)
    inv = work / "export_inv"; shutil.copytree(exp, inv)
    for p in inv.rglob("*.png"):
        im = Image.open(p).convert("RGBA"); a = np.array(im)
        a[..., :3] = 255 - a[..., :3]; Image.fromarray(a, "RGBA").save(p)
    for f in frames:
        try:
            s = work / f"s{f}.png"; i = work / f"i{f}.png"; v = work / f"v{f}.png"
            hds("screenshot", rom, "--frame", f, "--png", s)
            hds("screenshot", rom, "--frame", f, "--pack", exp, "--png", i)
            hds("screenshot", rom, "--frame", f, "--pack", inv, "--png", v)
            S = Image.open(s).convert("RGB"); I = np.array(Image.open(i).convert("RGB")); V = np.array(Image.open(v).convert("RGB"))
            S4 = np.array(S.resize((S.width * 4, S.height * 4), Image.NEAREST)) if I.shape[0] == S.height * 4 else np.array(S)
            if S4.shape != I.shape or S4.shape != V.shape:
                res["frames"][f] = {"error": "size mismatch %s %s %s" % (S4.shape, I.shape, V.shape)}; continue
            ident = float((S4 == I).all(axis=2).mean())
            changed = ~(S4 == V).all(axis=2)
            flat = S4.reshape(-1, 3); c = Counter(map(tuple, flat[::97])); bg = np.array(c.most_common(1)[0][0])
            fg = ~(S4 == bg).all(axis=2)
            res["frames"][f] = {"identity_equal": round(ident, 5), "covered_all": round(float(changed.mean()), 5),
                                "covered_nonbackdrop": round(float(changed[fg].mean()) if fg.any() else 1.0, 5),
                                "nonbackdrop_share": round(float(fg.mean()), 4)}
        except Exception as e:
            res["frames"][f] = {"error": str(e)[:160]}
except Exception as e:
    res["status"] = "error"; res["error"] = str(e)[:300]
res["seconds"] = round(time.time() - t0)
out_json.parent.mkdir(parents=True, exist_ok=True)
out_json.write_text(json.dumps(res, indent=1), "utf-8")
shutil.rmtree(work, ignore_errors=True)
print(json.dumps({k: v for k, v in res.items() if k != "frames"}), {f: v.get("covered_nonbackdrop", v.get("error")) for f, v in res["frames"].items()})

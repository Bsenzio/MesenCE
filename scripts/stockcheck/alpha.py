"""RetroArcDo HD Studio 0.9.3-alpha one-command path.

ROM -> fresh 1,800-frame discovery/catalog -> standard Mesen HD pack -> stock
Mesen 2.1.1 self-verify -> packs/ or _unverified/.

The package fingerprint (MesenCore.dll|Mesen.dll) is asserted at startup.  The
stock reference is the unmodified Mesen 2.1.1 binary shipped under StockMesen/;
its SHA-256 is asserted too.  No ROM is copied into the package or report.
"""
import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import time

import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXPECT = "d16c3dfce69749ab49fde46546f7fcb5652aa7484fffb285960e65792ec222f8"
STOCK_SHA = "d2eb03c2590c648bf329f127ebcfefd70130e7690a9e2ccdba8616faea1fe96b"
VERSION = "0.9.4-uifix"
FRAMES = list(range(90, 1801, 90))
SCALE = 2
TILE = 16


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def load(path, default=None):
    try:
        with open(path, encoding="utf-8-sig") as f:
            return json.load(f)
    except Exception:
        if default is not None:
            return default
        raise


def atomic_json(path, doc):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(doc, f, indent=1)
    os.replace(tmp, path)


def assert_package(expect=None):
    manifest_path = os.path.join(ROOT, "PACKAGE_MANIFEST.json")
    manifest = load(manifest_path, {})
    core = sha256(os.path.join(ROOT, "MesenCore.dll"))
    ui = sha256(os.path.join(ROOT, "Mesen.dll"))
    fp = hashlib.sha256((core + "|" + ui).encode("ascii")).hexdigest()
    if fp != EXPECT or manifest.get("packageFingerprint") != EXPECT:
        raise SystemExit("package fingerprint mismatch: %s" % fp)
    if expect and expect.lower() != fp:
        raise SystemExit("--expect-fingerprint mismatch: %s" % fp)
    stock = os.path.join(ROOT, "StockMesen", "Mesen.exe")
    if not os.path.exists(stock):
        raise SystemExit("stock reference missing: " + stock)
    if sha256(stock) != STOCK_SHA:
        raise SystemExit("stock Mesen 2.1.1 hash mismatch")
    return fp


def settings_template():
    return load(os.path.join(ROOT, "settings.default.json"))


def stock_settings_template():
    return load(os.path.join(ROOT, "settings.stock.json"))


def make_engine_home(work):
    home = os.path.join(work, "engine-home")
    os.makedirs(home, exist_ok=True)
    for name in ("MesenNesDB.txt", "MesenCore.dll", "libSkiaSharp.dll",
                 "libHarfBuzzSharp.dll"):
        src = os.path.join(ROOT, name if name != "MesenNesDB.txt" else
                           os.path.join("Dependencies", "MesenNesDB.txt"))
        if not os.path.exists(src):
            src = os.path.join(ROOT, name)
        shutil.copy2(src, os.path.join(home, name))
    s = settings_template()
    s["Nes"]["EnableHdPacks"] = True
    s["Emulation"]["EmulationSpeed"] = 0
    s["Preferences"]["SingleInstance"] = False
    s["Preferences"]["AutomaticallyCheckForUpdates"] = False
    s["Preferences"]["ConfirmExitResetPower"] = False
    s["Preferences"]["PauseWhenInBackground"] = False
    sw = s["Debug"]["ScriptWindow"]
    sw["AllowIoOsAccess"] = True
    sw["ScriptTimeout"] = 1
    sw["AutoStartScriptOnLoad"] = False
    atomic_json(os.path.join(home, "settings.json"), s)
    return home


def capture_catalog(rom, work, timeout):
    home = make_engine_home(work)
    cat = os.path.join(work, "catalog")
    log = os.path.join(work, "capture.log")
    env = os.environ.copy()
    env["MESEN_HOME"] = home
    cmd = [os.path.join(ROOT, "Mesen.exe"), "--hdstudio", rom, "--archaeology",
           "--arch-mode=deep", "--arch-dynamic", "--arch-frames=1800",
           "--out=" + cat, "--log=" + log]
    try:
        p = subprocess.run(cmd, env=env, stdout=subprocess.PIPE,
                           stderr=subprocess.STDOUT, timeout=timeout)
    except subprocess.TimeoutExpired:
        return None, "discovery/catalog exceeded %ds" % timeout, ""
    text = p.stdout.decode("utf-8", "replace")
    if p.returncode != 0:
        low = text.lower()
        if "unsupported mapper" in low or "mapper is not supported" in low:
            return None, "unsupported mapper (stock-compatible pack not possible)", text
        if "no identity" in low or "no visible" in low:
            return None, "no visible scene / no catalog entries", text
        return None, "discovery/catalog failed (exit %d)" % p.returncode, text
    graph = os.path.join(cat, "HdStudio", "archaeology", "evidence-graph.json")
    if not os.path.exists(graph):
        return None, "catalog missing evidence-graph.json", text
    return cat, "", text


def rom_mapper(rom):
    h = open(rom, "rb").read(16)
    mapper = (h[7] & 0xF0) | (h[6] >> 4)
    if h[7] & 0x08:
        mapper |= (h[8] & 0x0F) << 8
    return mapper


def rom_chr(rom):
    data = open(rom, "rb").read()
    h = data[:16]
    if h[:4] != b"NES\x1a":
        raise SystemExit("not an iNES/NES 2.0 ROM")
    prg = h[4] * 16384
    trainer = 512 if (h[6] & 4) else 0
    return data, data[16 + trainer + prg:], h


def read_tiles(cat):
    rom_pals, ram_keys = {}, {}
    path = os.path.join(cat, "HdStudio", "tiles.txt")
    if not os.path.exists(path):
        return rom_pals, ram_keys
    for line in open(path, encoding="utf-8", errors="replace"):
        if not line or line[0] == "#":
            continue
        parts = line.rstrip("\n").split("\t")
        if len(parts) < 2 or len(parts[1].strip()) != 8:
            continue
        key, pal = parts[0].strip().upper(), parts[1].strip().upper()
        if len(key) == 32:
            ram_keys[(key, pal)] = None
        else:
            try:
                norm = "%X" % int(key, 16)
            except ValueError:
                continue
            rom_pals.setdefault(norm, set()).add(pal)
    return rom_pals, ram_keys


def build_entries(rom, cat):
    data, chr_data, h = rom_chr(rom)
    tiles = [chr_data[i * 16:(i + 1) * 16] for i in range(len(chr_data) // 16)]
    tile_hash = [hashlib.sha256(t).hexdigest() for t in tiles]
    graph = load(os.path.join(cat, "HdStudio", "archaeology", "evidence-graph.json"))
    patterns = {}
    hash_to_pat = {}
    for node in graph.get("nodes") or []:
        if node.get("type") != "pattern":
            continue
        props = node.get("properties") or {}
        try:
            first = int(props.get("firstTileIndex", "-1"))
        except ValueError:
            continue
        if first < 0:
            continue
        pat = "%X" % first
        sha = (props.get("sha256") or "").lower()
        palettes = [p.upper() for p in (props.get("observedPalettes") or "").split(",")
                    if len(p) == 8]
        patterns[pat] = {"first": first, "sha": sha, "palettes": palettes}
        if sha:
            hash_to_pat[sha] = pat
    rom_pals, ram_keys = read_tiles(cat)
    entries = []
    if len(chr_data) >= 16:
        aliases = {}
        for pat, meta in patterns.items():
            sha = meta["sha"] or (tile_hash[meta["first"]] if meta["first"] < len(tiles) else "")
            aliases[pat] = [i for i, th in enumerate(tile_hash) if th == sha]
            if not aliases[pat] and meta["first"] < len(tiles):
                aliases[pat] = [meta["first"]]
        index_to_pat = {}
        for pat, ids in aliases.items():
            for i in ids:
                index_to_pat.setdefault("%X" % i, pat)
        for key, pals in rom_pals.items():
            pat = index_to_pat.get(key)
            if not pat:
                continue
            for p in pals:
                if p not in patterns[pat]["palettes"]:
                    patterns[pat]["palettes"].append(p)
        seen = set()
        for pat, meta in sorted(patterns.items()):
            for index in sorted(aliases.get(pat) or []):
                if index >= len(tiles):
                    continue
                tile = tiles[index]
                if not any(tile):
                    continue
                for pal in meta["palettes"]:
                    k = ("%X" % index, pal)
                    if k in seen:
                        continue
                    seen.add(k)
                    entries.append({"pattern": k[0], "palette": pal, "tile": tile})
    else:
        for (key, pal) in sorted(ram_keys):
            tile = bytes.fromhex(key)
            if any(tile):
                entries.append({"pattern": key, "palette": pal, "tile": tile})
    return entries


def palette_rgb(settings):
    values = settings.get("Nes", {}).get("UserPalette") or []
    out = []
    for v in values[:64]:
        v = int(v)
        out.append(((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF))
    if len(out) < 64:
        out = [(0x66, 0x66, 0x66)] * 64
    return out


def decode_tile(data):
    rows = []
    for y in range(8):
        lo, hi = data[y], data[y + 8]
        rows.append([((lo >> (7 - x)) & 1) | (((hi >> (7 - x)) & 1) << 1)
                     for x in range(8)])
    return rows


def author_pack(rom, pack, entries, settings):
    os.makedirs(pack, exist_ok=True)
    n = len(entries)
    pal = palette_rgb(settings)
    if n == 0:
        with open(os.path.join(pack, "hires.txt"), "w", encoding="utf-8",
                  newline="\n") as f:
            f.write("<ver>109\n<scale>2\n<supportedRom>%s\n" %
                    hashlib.sha1(open(rom, "rb").read()).hexdigest().upper())
        return 0
    cols = min(64, n)
    rows = (n + cols - 1) // cols
    atlas = np.zeros((rows * TILE, cols * TILE, 4), dtype=np.uint8)
    lines = ["<ver>109", "<scale>2",
             "<supportedRom>%s" % hashlib.sha1(open(rom, "rb").read()).hexdigest().upper()]
    for i, e in enumerate(entries):
        x = (i % cols) * TILE
        y = (i // cols) * TILE
        tr = decode_tile(e["tile"])
        colors = [int(e["palette"][k:k + 2], 16) & 0x3F for k in range(0, 8, 2)]
        cell = np.zeros((8, 8, 4), dtype=np.uint8)
        for yy in range(8):
            for xx in range(8):
                v = tr[yy][xx]
                if v:
                    r, g, b = pal[colors[min(v, 3)]]
                    cell[yy, xx] = (r, g, b, 255)
        atlas[y:y + TILE, x:x + TILE] = np.repeat(np.repeat(cell, 2, axis=0), 2, axis=1)
        lines.append("<tile>0,%s,%s,%d,%d,1,N" % (e["pattern"], e["palette"], x, y))
    Image.fromarray(atlas, "RGBA").save(os.path.join(pack, "identity.png"))
    lines.insert(3, "<img>identity.png")
    with open(os.path.join(pack, "hires.txt"), "w", encoding="utf-8",
              newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    return n


def make_stock_home(work):
    home = os.path.join(work, "stock-home")
    os.makedirs(home, exist_ok=True)
    exe = os.path.join(home, "Mesen.exe")
    if not os.path.exists(exe):
        shutil.copy2(os.path.join(ROOT, "StockMesen", "Mesen.exe"), exe)
    open(os.path.join(home, "portable"), "w").close()
    shutil.copy2(os.path.join(ROOT, "Dependencies", "MesenNesDB.txt"),
                 os.path.join(home, "MesenNesDB.txt"))
    s = stock_settings_template()
    s["Nes"]["EnableHdPacks"] = True
    s["Emulation"]["EmulationSpeed"] = 300
    s["Preferences"]["SingleInstance"] = False
    s["Preferences"]["AutomaticallyCheckForUpdates"] = False
    s["Preferences"]["ConfirmExitResetPower"] = False
    s["Preferences"]["PauseWhenInBackground"] = False
    sw = s["Debug"]["ScriptWindow"]
    sw["AllowIoOsAccess"] = True
    sw["ScriptTimeout"] = 0
    sw["AutoStartScriptOnLoad"] = False
    atomic_json(os.path.join(home, "settings.json"), s)
    return home


def run_stock(home, rom, pack_dir, outdir, prefix, frames, timeout=600):
    os.makedirs(outdir, exist_ok=True)
    stem = os.path.splitext(os.path.basename(rom))[0].strip().rstrip(".")
    dst = os.path.join(home, "roms", stem + "__" + prefix + ".nes")
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    shutil.copy2(rom, dst)
    packdst = os.path.join(home, "HdPacks", stem + "__" + prefix)
    shutil.rmtree(packdst, ignore_errors=True)
    if pack_dir:
        shutil.copytree(pack_dir, packdst)
    env = os.environ.copy()
    env.update({"C3_RANGE": "90,90,1800", "C3_FRAMES": "", "C3_MULTI": "",
                "C3_EXTRA": "", "C3_EXTRA2": "", "C3_OUT": outdir,
                "C3_PREFIX": prefix})
    for i in range(3, 7):
        env.pop("C3_EXTRA%d" % i, None)
    log = os.path.join(outdir, prefix + ".log")
    started = time.perf_counter()
    with open(log, "w", encoding="utf-8", errors="replace") as lf:
        p = subprocess.Popen([os.path.join(home, "Mesen.exe"), "--testRunner",
                              os.path.join(ROOT, "Tools", "stock_capture.lua"),
                              dst, "--enableStdout", "--doNotSaveSettings",
                              "--timeout=%d" % max(60, timeout)],
                             cwd=home, env=env, stdout=lf, stderr=subprocess.STDOUT)
        deadline = time.time() + timeout
        while p.poll() is None:
            n = len([f for f in os.listdir(outdir) if f.startswith(prefix + "_")
                     and f.endswith(".png") and os.path.getsize(os.path.join(outdir, f)) > 0])
            if n >= len(frames):
                time.sleep(0.5)
                p.kill()
                break
            if time.time() > deadline:
                p.kill()
                break
            time.sleep(0.2)
        try:
            p.wait(timeout=10)
        except Exception:
            pass
    shots = [f for f in os.listdir(outdir) if f.startswith(prefix + "_")
             and f.endswith(".png") and os.path.getsize(os.path.join(outdir, f)) > 0]
    sizes = []
    if shots:
        with Image.open(os.path.join(outdir, sorted(shots)[0])) as im:
            sizes = list(im.size)
    return {"pngCount": len(shots), "firstSize": sizes,
            "wallSeconds": round(time.perf_counter() - started, 2),
            "log": log}


def load_mask(path):
    rows = {}
    if not os.path.exists(path):
        return rows
    header = None
    for line in open(path, encoding="utf-8", errors="replace"):
        line = line.rstrip("\n")
        if not line:
            continue
        if header is None:
            header = line.split("\t")
            continue
        p = line.split("\t")
        if len(p) != len(header):
            continue
        d = dict(zip(header, p))
        try:
            rows[int(d["frame"])] = {"maskStart": int(d["maskStart"]),
                                     "emphasis": int(d["emphasis"]),
                                     "grayscale": int(d["grayscale"])}
        except ValueError:
            continue
    return rows


def gains(mask):
    hd, sd = [1.0, 1.0, 1.0], [1.0, 1.0, 1.0]
    bits = (mask >> 5) & 7
    for bit, ch in ((1, 0), (2, 1), (4, 2)):
        if bits & bit:
            hd[ch] *= 1.1
            for o in range(3):
                if o != ch:
                    hd[o] *= 0.9
                    sd[o] *= 0.84
    return hd, sd


def emphasis(hd_path, sd_path, mask, gate):
    hd = np.asarray(Image.open(hd_path).convert("RGB"), dtype=np.float64)
    im = Image.open(sd_path).convert("RGB")
    if im.size != (hd.shape[1], hd.shape[0]):
        im = im.resize((hd.shape[1], hd.shape[0]), Image.Resampling.NEAREST)
    sd = np.asarray(im, dtype=np.float64)
    hg, sg = gains(mask)
    a, b = hd / np.array(hg), sd / np.array(sg)
    for c in range(3):
        if hg[c] > 1.0:
            a[:, :, c] = np.where(hd[:, :, c] >= 255.0, 255.0, a[:, :, c])
        if sg[c] > 1.0:
            b[:, :, c] = np.where(sd[:, :, c] >= 255.0, 255.0, b[:, :, c])
    err = np.abs(a - b)
    maxerr = float(err.max())
    meanerr = float(err.mean())
    within2 = float((err.max(axis=2) <= 2.0).mean())
    if gate == "strict":
        return maxerr <= 2.0
    return within2 >= 0.999 and meanerr < 0.5


def pack_scale(pack):
    for line in open(os.path.join(pack, "hires.txt"), encoding="utf-8-sig"):
        if line.startswith("<scale>"):
            return int(line[len("<scale>"):].strip())
    return 1


def verify(rom, pack, work, timeout=600):
    home = make_stock_home(work)
    out = os.path.join(work, "verify")
    ide = run_stock(home, rom, pack, os.path.join(out, "ide"), "ide", FRAMES, timeout)
    orig = run_stock(home, rom, None, os.path.join(out, "orig"), "orig", FRAMES, timeout)
    if ide["pngCount"] < len(FRAMES) or orig["pngCount"] < len(FRAMES):
        return {"ok": False, "failureClass": "pack-error",
                "reason": "stock captured %d/%d identity, %d/%d original" %
                (ide["pngCount"], len(FRAMES), orig["pngCount"], len(FRAMES)),
                "stock": {"ide": ide, "orig": orig}}
    scale = pack_scale(pack)
    if ide["firstSize"] != [256 * scale, 240 * scale]:
        return {"ok": False, "failureClass": "pack-error",
                "reason": "identity pack did not activate in stock (%s)" %
                ide["firstSize"], "stock": {"ide": ide, "orig": orig}}
    if orig["firstSize"] != [256, 240]:
        return {"ok": False, "failureClass": "pack-error",
                "reason": "stock original render is %s" % orig["firstSize"],
                "stock": {"ide": ide, "orig": orig}}
    for tag, run in (("ide", ide), ("orig", orig)):
        try:
            text = open(run["log"], encoding="utf-8", errors="replace").read()
        except Exception:
            text = ""
        errors = [l for l in text.splitlines() if "HDPack" in l
                  and "Loaded with 0 errors" not in l
                  and "Invalid album+track combination" not in l]
        if errors:
            return {"ok": False, "failureClass": "pack-error",
                    "reason": "stock HD-pack parse error: %s" % errors[:2],
                    "stock": {"ide": ide, "orig": orig}}
    masks = load_mask(os.path.join(out, "ide", "ide_mask.tsv"))
    raw = strict = loose = 0
    fully = []
    frames = []
    for f in FRAMES:
        hd = os.path.join(out, "ide", "ide_%05d.png" % f)
        sd = os.path.join(out, "orig", "orig_%05d.png" % f)
        if not (os.path.exists(hd) and os.path.exists(sd)):
            continue
        a = np.asarray(Image.open(hd).convert("RGB"), dtype=np.int16)
        b = np.asarray(Image.open(sd).convert("RGB").resize(
            (a.shape[1], a.shape[0]), Image.Resampling.NEAREST), dtype=np.int16)
        ch = np.any(a != b, axis=2)
        changed = float(ch.mean())
        exact = not bool(ch.any())
        m = masks.get(f, {"maskStart": 0, "emphasis": 0, "grayscale": 0})
        raw += int(exact)
        st = bool(exact or (m["emphasis"] and emphasis(hd, sd, m["maskStart"], "strict")))
        lo = bool(exact or emphasis(hd, sd, m["maskStart"], "loose"))
        strict += int(st)
        loose += int(lo)
        if changed >= 0.999:
            fully.append(f)
        frames.append({"frame": f, "rawExact": exact, "strictAware": st,
                       "looseAware": lo, "changedShare": changed,
                       "mask": m["maskStart"]})
    n = len(frames)
    raw_rate = raw / max(1, n)
    strict_rate = strict / max(1, n)
    loose_rate = loose / max(1, n)
    reason = ""
    ok = True
    failure_class = ""
    if fully:
        ok = False
        failure_class = "fully-mismatched"
        reason = "fully mismatched frame(s): %s" % fully[:5]
    elif raw_rate < 0.9 and strict_rate < 0.9:
        ok = False
        failure_class = "identity"
        reason = "raw %.1f%% and strict-aware %.1f%% are both below 90%%" % (
            raw_rate * 100, strict_rate * 100)
    return {"ok": ok, "failureClass": failure_class, "reason": reason, "frames": n,
            "rawExact": raw, "rawRate": raw_rate,
            "strictAware": strict, "strictRate": strict_rate,
            "looseAware": loose, "looseRate": loose_rate,
            "fullyMismatched": fully, "frameRows": frames,
            "stock": {"ide": ide, "orig": orig}}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("rom", nargs="?")
    ap.add_argument("--out", default=os.path.join(os.getcwd(), "hdstudio-output"))
    ap.add_argument("--pack", default="")
    ap.add_argument("--expect-fingerprint", default="")
    ap.add_argument("--timeout", type=int, default=600)
    ap.add_argument("--report-issue", action="store_true")
    args = ap.parse_args()
    fp = assert_package(args.expect_fingerprint)
    if not args.rom or not os.path.exists(args.rom):
        raise SystemExit("usage: hdstudio.cmd <rom.nes> [--out DIR] [--expect-fingerprint HEX]")
    rom = os.path.abspath(args.rom)
    sha = sha256(rom)
    stem = os.path.splitext(os.path.basename(rom))[0].strip().rstrip(".")
    out = os.path.abspath(args.out)
    os.makedirs(out, exist_ok=True)
    work = os.path.join(out, "_work", sha[:12])
    if os.path.isdir(work):
        shutil.rmtree(work)
    os.makedirs(work)
    started = time.time()
    if args.pack:
        pack = os.path.abspath(args.pack)
        if not os.path.isdir(pack):
            raise SystemExit("pack folder missing: " + pack)
        cat = ""
    else:
        cat, err, text = capture_catalog(rom, work, args.timeout)
        if not cat:
            status = {"rom": os.path.basename(rom), "romSha256": sha,
                      "packageFingerprint": fp, "version": VERSION,
                      "status": "no-scene" if "no visible" in err else
                                ("unsupported-mapper" if "unsupported" in err else "crash"),
                      "reason": err, "seconds": round(time.time() - started, 1)}
            atomic_json(os.path.join(out, "status", stem + ".json"), status)
            raise SystemExit("ERROR: " + err)
        assets = os.path.join(cat, "HdStudio", "assets", "assets.json")
        if not os.path.exists(assets):
            status = {"rom": os.path.basename(rom), "romSha256": sha,
                      "packageFingerprint": fp, "version": VERSION,
                      "status": "pack-error",
                      "reason": "catalog assets.json missing (mapper %d; known mapper-396 case); no pack written" %
                                rom_mapper(rom),
                      "seconds": round(time.time() - started, 1)}
            atomic_json(os.path.join(out, "status", stem + ".json"), status)
            raise SystemExit("ERROR: pack-error: catalog assets.json missing "
                             "(mapper %d; known mapper-396 case). Use report-issue." %
                             rom_mapper(rom))
        entries = build_entries(rom, cat)
        if not entries:
            status = {"rom": os.path.basename(rom), "romSha256": sha,
                      "packageFingerprint": fp, "version": VERSION,
                      "status": "no-scene",
                      "reason": "catalog produced no identity entries",
                      "seconds": round(time.time() - started, 1)}
            atomic_json(os.path.join(out, "status", stem + ".json"), status)
            raise SystemExit("ERROR: no identity entries; no pack written")
        pack = os.path.join(work, "pack-identity")
        n = author_pack(rom, pack, entries, settings_template())
        if n == 0:
            raise SystemExit("ERROR: empty identity pack")
    result = verify(rom, pack, work, args.timeout)
    status = {"rom": os.path.basename(rom), "romSha256": sha,
              "packageFingerprint": fp, "version": VERSION,
              "seconds": round(time.time() - started, 1),
              "packTiles": len([l for l in open(os.path.join(pack, "hires.txt"),
                                                encoding="utf-8") if l.startswith("<tile>")]),
              "verify": {k: v for k, v in result.items() if k != "frameRows"},
              "frames": result.get("frameRows")}
    if result["ok"]:
        dest = os.path.join(out, "packs", stem)
        shutil.rmtree(dest, ignore_errors=True)
        shutil.copytree(pack, dest)
        status["status"] = "ok"
        status["pack"] = dest
        print("OK: %s -> %s (raw %.1f%%, strict %.1f%%, loose %.1f%%)" % (
            os.path.basename(rom), dest, result["rawRate"] * 100,
            result["strictRate"] * 100, result["looseRate"] * 100))
    else:
        dest = os.path.join(out, "_unverified", stem)
        shutil.rmtree(dest, ignore_errors=True)
        shutil.copytree(pack, dest)
        status["status"] = ("pack-error" if result.get("failureClass") == "pack-error"
                            else "unverified")
        status["pack"] = dest
        status["reason"] = result["reason"]
        print("WARNING: %s PACK: %s" % (status["status"].upper(), result["reason"]))
        print("WARNING: moved to %s" % dest)
    atomic_json(os.path.join(out, "status", stem + ".json"), status)
    if args.report_issue:
        sys.path.insert(0, os.path.join(ROOT, "Tools"))
        import report_issue
        report_issue.write_report(rom, out, status)
    print(json.dumps({k: status[k] for k in ("status", "packTiles", "seconds",
                                             "reason") if k in status}, indent=1))


if __name__ == "__main__":
    main()

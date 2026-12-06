"""Build a self-contained RetroArcDo HD Studio folder and ZIP (no .NET install needed).

  python scripts/hdstudio_package_standalone.py --version 0.10.0-alpha --support DIR --out DIR

--support  folder holding StockMesen/, settings.default.json, settings.stock.json,
           Dependencies/MesenNesDB.txt and LICENSE (an earlier tool package works).
--out      parent folder for the new package. Existing packages are never overwritten.

Build the C++ core first (build.cmd core). Python with Pillow and numpy is still
needed at run time for the stock-Mesen check.
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import time
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
BIN = REPO / "bin" / "win-x64" / "Release"


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def git(*args):
    return subprocess.run(["git", "-C", str(REPO), *args], capture_output=True, text=True, check=True).stdout.strip()


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--version", required=True)
    ap.add_argument("--support", required=True, type=Path)
    ap.add_argument("--out", required=True, type=Path)
    ap.add_argument("--dotnet", default="dotnet")
    args = ap.parse_args()

    name = "RetroArcDoHDStudio-" + args.version
    out = args.out.resolve() / name
    if out.exists() or out.with_suffix(out.suffix + ".zip").exists():
        raise SystemExit("refusing to overwrite " + str(out))
    core = BIN / "MesenCore.dll"
    if not core.is_file():
        raise SystemExit("build the C++ core first: " + str(core))

    subprocess.run([args.dotnet, "publish", str(REPO / "UI" / "UI.csproj"), "-c", "Release", "-r", "win-x64",
                    "--self-contained", "true", "-p:Platform=x64", "-p:SolutionDir=" + str(REPO) + os.sep,
                    "-p:SelfContained=true", "-o", str(out)], check=True)
    # The build step leaves the .NET runtime in bin\Release; remove it so the dev build stays framework-dependent.
    for stale in ("coreclr.dll", "hostfxr.dll", "hostpolicy.dll", "clrjit.dll", "System.Private.CoreLib.dll", "createdump.exe"):
        (BIN / stale).unlink(missing_ok=True)

    shutil.copy2(core, out / "MesenCore.dll")
    shutil.copy2(out / "Mesen.exe", out / "RetroArcDoHDStudio.exe")
    shutil.copytree(args.support / "StockMesen", out / "StockMesen")
    for item in ("settings.default.json", "settings.stock.json", "LICENSE"):
        shutil.copy2(args.support / item, out / item)
    (out / "Dependencies").mkdir(exist_ok=True)
    shutil.copy2(args.support / "Dependencies" / "MesenNesDB.txt", out / "Dependencies" / "MesenNesDB.txt")
    shutil.copy2(REPO / "THIRD_PARTY_COMPONENTS.md", out / "THIRD_PARTY_COMPONENTS.md")

    tools = out / "Tools"
    tools.mkdir(exist_ok=True)
    for script in [REPO / "scripts" / "reconstruction.py", *(REPO / "scripts").glob("reconstruction_*.py"),
                   REPO / "scripts" / "stockcheck" / "stock_capture.lua"]:
        shutil.copy2(script, tools / script.name)

    fingerprint = hashlib.sha256(
        (sha256(out / "MesenCore.dll") + "|" + sha256(out / "Mesen.dll")).encode("ascii")).hexdigest()
    # The stock check asserts the exact build it ships with.
    alpha = (REPO / "scripts" / "stockcheck" / "alpha.py").read_text("utf-8")
    alpha, a = re.subn(r'^EXPECT = "[0-9a-f]{64}"', 'EXPECT = "%s"' % fingerprint, alpha, flags=re.M)
    alpha, b = re.subn(r'^VERSION = "[^"]*"', 'VERSION = "%s"' % args.version, alpha, flags=re.M)
    assert a == 1 and b == 1
    (tools / "alpha.py").write_text(alpha, "utf-8", newline="\n")

    commit = git("rev-parse", "HEAD")
    dirty = bool(git("status", "--porcelain", "--untracked-files=no"))
    manifest = {
        "version": args.version,
        "generatedAtUtc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "packageFingerprint": fingerprint,
        "sourceCommit": commit,
        "sourceHasUncommittedChanges": dirty,
        "engineFiles": {n: {"sha256": sha256(out / n)}
                        for n in ("MesenCore.dll", "Mesen.dll", "RetroArcDoHDStudio.exe")},
    }
    (out / "PACKAGE_MANIFEST.json").write_text(json.dumps(manifest, indent=1), "utf-8")
    (out / "README.txt").write_text(
        "RetroArcDo HD Studio %s\r\n\r\n"
        "Run RetroArcDoHDStudio.exe for the Studio, or Mesen.exe for the emulator (Tools menu opens the Studio).\r\n"
        "No .NET install is needed. The stock-Mesen check needs Python with Pillow and numpy on PATH.\r\n"
        "The reconstruction workshop also needs requests and onnxruntime.\r\n\r\n"
        "GPLv3 (see LICENSE). Source commit: %s\r\n" % (args.version, commit), "utf-8", newline="")

    banned = [str(p.relative_to(out)) for p in out.rglob("*")
              if p.suffix.lower() in (".nes", ".fds", ".sav") or p.name.lower() in ("hires.txt", "identity.png")]
    assert not banned, banned
    for cache in out.rglob("__pycache__"):
        shutil.rmtree(cache)

    files = sorted(p for p in out.rglob("*") if p.is_file())
    (out / "SHA256SUMS.txt").write_text(
        "".join("%s  %s\n" % (sha256(p), p.relative_to(out).as_posix()) for p in files), "utf-8", newline="\n")
    archive = args.out.resolve() / (name + "-win-x64.zip")
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED) as z:
        for p in sorted(q for q in out.rglob("*") if q.is_file()):
            z.write(p, name + "/" + p.relative_to(out).as_posix())
    print(json.dumps({"folder": str(out), "zip": str(archive), "sha256": sha256(archive),
                      "fingerprint": fingerprint, "uncommitted": dirty}, indent=1))


if __name__ == "__main__":
    main()

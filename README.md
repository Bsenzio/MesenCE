# RetroArcDo HD Studio

**A graphical workshop that turns NES games into HD-pack remasters, built on a fork of Mesen Community Edition.**
The ROM and the gameplay are never modified: everything is exported as a standard Mesen HD pack
(`hires.txt` + PNG sheets) that stock Mesen 2.1.1 can load.

Version **0.10.0-alpha** Â· GPLv3 Â· engine developed with DeepSeek, then reviewed and extended with Claude, ChatGPT and Codex.

![Home](docs/img/ui-home.png)

## What the engine does

1. **Automatic discovery.** Runs the game headless for about 1,800 frames and records which tiles, sprites,
   metasprites and background blocks appear, in which palettes and from which pattern tables. No manual exploration.
2. **Identity pack.** Builds a base HD pack that must look pixel-identical to the original in stock Mesen.
   This is the safety guarantee: you only ever change what you replace.
3. **Stock self-check.** Plays the game again in stock Mesen 2.1.1 with and without the pack and compares frames.
   Each game ends as `ok` or `unverified` with the reason in a status JSON.
4. **Replace and export.** Import your own 4x art for any asset, preview it in the real emulator, export the pack.

One command does steps 1 to 3: `python Tools\alpha.py ROM --out DIR`.
A headless CLI (`tools/cli/hds.py`: discover, list, preview, screenshot, replace, status, build, verify, export) drives the same engine.

## The interface

| Discovery | Pose gallery |
|---|---|
| ![Discover](docs/img/ui-discover.png) | ![Poses](docs/img/ui-gallery.png) |

* **Home**: recent projects (each game once), open ROM, open pack.
* **Play**: run the game with the pack; options and automatic discovery.
* **Artwork**: original and HD canvas side by side, import art, paint, workshop tools.
* **Poses**: thumbnail library of what the engine found, with identical poses grouped (x3, x116 badges), search and filters.
* **Export**: validated Mesen HD pack.

![Artwork](docs/img/ui-artwork.png)

## What has been achieved

Measured on the 0.10.0-alpha build (fingerprint `c30f10b6...cf140`) against stock Mesen 2.1.1. Criteria were written before running ([validation](HDSTUDIO_VALIDATION.md)).

| Check | Result |
|---|---|
| Random holdout, 40 licensed-library games (seed 20261205) | **37/40 ok** (CHR-ROM 19/20, CHR-RAM 18/20) |
| Homebrew set, 26 ROMs | **24/26 ok** (92.3%) |
| Regression suites | 18 of 19 pass; the remaining one is a UI-automation test for a button that became a menu item |
| Bubble Bobble, import, build, stock check, export | 0 px differ at frames 300-1500; 1,360 px at frames 2100 and 3000 |

Failures are reported, not hidden: Top Gun - Dual Fighters, DuckTales 2, Ultima - Warriors of Destiny (holdout);
`dig` and `golf` (homebrew). A full-library run (1,291 + 26 ROMs, with determinism repeats) is scheduled and will be added here.
Not covered yet: authored art across many games, title screens beyond the sampled frames, long hands-on sessions.

### The pipeline in action

Bubble Bobble with an engine-generated pack loaded in stock Mesen (right), 4x resolution. The base pack is pixel-identical by design,
so this proves the pipeline, not new art:

![Bubble Bobble](docs/img/compare-bubble-bobble.png)

### Reconstruction concepts: Castlevania

These images show the target quality. The 4x art was **generated with ChatGPT by the project author**, then loaded through the engine as an HD pack;
the engine discovers the poses and places the art, it does not generate it. On the left of each pair is the original NES sprite.

![Castlevania poses](docs/img/cv-enemies.png)
![Castlevania whip](docs/img/cv-whip.png)
![Stage 10](docs/img/cv-stage10.png)
![Stage 16](docs/img/cv-stage16.png)

## Running it

Download the `RetroArcDoHDStudio-0.10.0-alpha-win-x64.zip` release. No .NET install is needed. Run `RetroArcDoHDStudio.exe`
(or `Mesen.exe`; the Tools menu opens the Studio). The stock check needs Python with Pillow and numpy on PATH.
Details: [HDSTUDIO.md](HDSTUDIO.md). Build from source: [COMPILING.md](COMPILING.md).
Packaging: `python scripts/hdstudio_package_standalone.py --version 0.10.0-alpha --support DIR --out DIR`.

## Status and limits

Alpha. It works best on CHR-ROM and common mappers; some mapper-specific cases fail verification and are listed as `unverified`.
Upstream MesenCE forbids AI-generated code, so these changes are kept in this fork and not proposed upstream.

---

# Mesen Community Edition (upstream README)

Mesen is a multi-system emulator for Windows, Linux, and macOS. It supports NES, SNES, Game Boy (GB/SGB/GBC), Game Boy Advance, PC Engine, SMS/Game Gear, and WonderSwan (WS/WSC).

This is a community-managed fork, created to maintain and expand this emulator into the future.

## Releases

The latest stable version is available from the [releases page on GitHub](https://github.com/nesdev-org/MesenCE/releases).

## Development Builds

[![Mesen](https://github.com/nesdev-org/MesenCE/actions/workflows/build.yml/badge.svg)](https://github.com/nesdev-org/MesenCE/actions/workflows/build.yml?query=branch%3Amaster)

* [Windows](https://nightly.link/nesdev-org/MesenCE/workflows/build/master/Mesen%20%28Windows%20-%20net10.0%20-%20AoT%29.zip)
  * Windows 7 or higher is required. Windows 7 users must use SP1 and have all updates installed.
* [Linux x64](https://nightly.link/nesdev-org/MesenCE/workflows/build/master/Mesen%20%28Linux%20-%20ubuntu-22.04%20-%20clang_aot%29.zip)  (requires **SDL2**)  
* [Linux ARM64](https://nightly.link/nesdev-org/MesenCE/workflows/build/master/Mesen%20%28Linux%20-%20ubuntu-22.04-arm%20-%20clang_aot%29.zip)  (requires **SDL2**)  
* [macOS - Intel](https://nightly.link/nesdev-org/MesenCE/workflows/build/master/Mesen%20%28macOS%20-%20macos-15-intel%20-%20clang_aot%29.zip)  (requires **SDL2**)  
* [macOS - Apple Silicon](https://nightly.link/nesdev-org/MesenCE/workflows/build/master/Mesen%20%28macOS%20-%20macos-15%20-%20clang_aot%29.zip)  (requires **SDL2**)  

#### <ins>Notes</ins> ####

* Other builds are also available in the [Actions](https://github.com/nesdev-org/MesenCE/actions/workflows/build.yml?query=branch%3Amaster) tab.
* **macOS**: Builds are self-signed and will require approval via Gatekeeper before they are able to be run.  
* **SteamOS**: See [SteamOS.md](SteamOS.md)  

## Compiling

See [COMPILING.md](COMPILING.md)

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md)

## License

Mesen is available under the GPL V3 license.  Full text here: <http://www.gnu.org/licenses/gpl-3.0.en.html>

Copyright (C) 2014-2026 Sour, 2026 contributors

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <http://www.gnu.org/licenses/>.

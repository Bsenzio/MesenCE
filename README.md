# RetroArcDo HD Studio

**Version 0.10.0-alpha** Â· GPLv3 Â· fork of Mesen Community Edition

RetroArcDo HD Studio is a research and authoring tool that studies how an NES game draws its own graphics, builds a
machine-readable catalogue of every graphical asset it finds, and uses that catalogue to produce high-resolution
**HD packs** (`hires.txt` plus PNG sheets) that stock Mesen 2.1.1 can load. The ROM and the gameplay are never modified.

> **Status: alpha, validation in progress.** The numbers below are measured. Claims that are not yet measured are marked as such.

## 1. Abstract

NES graphics are built from 8x8 tiles that the hardware assembles into sprites and backgrounds. Remastering a game
therefore needs an answer to a concrete question: *which tile combinations, in which palettes and positions, make up each
visible object?* We answer it automatically by running the game headless, recording the PPU's tile, palette and position
data per frame, and grouping what is observed into assets. The result is a per-game catalogue that is
(a) sufficient to export a base HD pack that is pixel-identical to the original, and (b) addressable, so that individual
assets can later be replaced by higher-resolution art. On a random holdout of 40 licensed games the pipeline reached a
verified result on 37 (92.5%); on 26 homebrew ROMs, on 24 (92.3%).

## 2. Method

![Pipeline](docs/img/fig-pipeline.png)

1. **Discovery.** The game runs for about 1,800 frames with deterministic input. For every frame the engine records the
   tiles drawn, their palette, flip bits, pattern-table source and screen position. Tiles are identified by their *content*,
   not only by their address, so CHR-RAM games that copy tiles into video memory are handled.
2. **Asset formation.** Co-occurring tiles are grouped into *assets*: backgrounds blocks, sprites, metasprites (several tiles
   that move together) and *poses* (a metasprite in one animation state). Identical poses seen in many places are merged
   and counted (the x3 and x116 badges in the gallery).
3. **Identity pack.** A base `hires.txt` is generated in which every asset maps to itself at 4x scale. By construction the
   game must look identical.
4. **Stock verification (the identity test).** The game is replayed in unmodified Mesen 2.1.1 with and without the pack and
   frames are compared. A game is `ok` only if they match; otherwise it is `unverified` and the reason is stored in a status
   JSON. Stock Mesen is the only compatibility reference.
5. **Replacement and export.** Any asset can be replaced by 4x art; the pack is rebuilt, re-verified and exported.

One command runs steps 1 to 4: `python Tools\alpha.py ROM --out DIR`. A scriptable CLI (`tools/cli/hds.py`) exposes
discover, list, preview, screenshot, replace, status, build, verify and export.

Reproducibility: every result is tied to a **package fingerprint**, `sha256(sha256(MesenCore.dll) | sha256(Mesen.dll))`.
A new build gets a new fingerprint and results from different builds are never mixed in one table.

## Direction: agent-ready remastering (proposal, not yet evaluated)

The catalogue is meant to be the grounding layer between a generative model (or a human artist) and a game's graphics.
The scriptable interface (`tools/cli/hds.py`, JSON in and out) already supports the loop below; a dedicated MCP server and an
end-to-end study with an LLM have **not** been built yet. Planned hypotheses (speed, safety, coverage, art quality, text translation)
are listed in the [short paper](docs/paper/RetroArcDo_HDStudio_short_paper.pdf), together with a [prior-art check](docs/paper/literature_review.md).

![Loop](docs/img/fig-loop.png)
## 3. The interface

<table><tr><td align="center" valign="top"><img src="docs/img/fig-home.png" width="440"><br><sub>Fig. 1. Home: open a game, open or continue a project.</sub></td><td align="center" valign="top"><img src="docs/img/fig-artwork.png" width="440"><br><sub>Fig. 2. Artwork: original NES (left) and HD replacement (right) of one asset.</sub></td></tr></table>

<p align="center"><img src="docs/img/fig-gallery.png" width="560"><br><sub>Fig. 3. Asset gallery from Castlevania (4,087 assets found); identical poses are grouped and counted (badges).</sub></p>

* **Home**: recent projects (each game listed once). **Play**: run the game with the pack. **Artwork**: canvas, import, paint, workshop.
* **Poses**: the catalogue as thumbnails, searchable, with grouping and filters. **Export**: validated Mesen HD pack.

## 4. The catalogue (database)

Each game produces a self-contained project folder with an evidence graph, an asset catalogue (`assets.json`) and a pack.
Records are keyed by **hardware identity** (content hash of the tile data, palette, flips, bank), not by a human label, so
they are stable across runs and comparable across games.

| Field | Meaning |
|---|---|
| asset id + kind | sprite, metasprite, pose, background block, raw pattern |
| hardware key(s) | content hashes of the tiles that compose it |
| occurrences / stages | how many sampled checkpoints show it and where |
| palette, flips, size | exact rendering context |
| provenance | which run, build fingerprint and evidence produced it |
| verification status | `ok` / `unverified` with reason per game |

Current state: one catalogue per processed game. Example: Castlevania yields 4,087 assets, shown as 980 pose groups after
deduplication. The 1,291-ROM licensed library plus 26 homebrew ROMs is the target corpus; a complete run is **scheduled and not yet
finished**, so no corpus-level statistics are claimed here.

### Type of search

The engine performs **content-addressed visual search**: given an observed on-screen object it locates, by tile content and
context, the exact hardware assets that produced it, and conversely lists every place an asset appears. This is what makes
selective replacement possible without playing the game by hand.

## 5. Results

![Results](docs/img/fig-results.png)

Measured on build 0.10.0-alpha (fingerprint `c30f10b6...cf140`) against stock Mesen 2.1.1. Criteria were written before the run
([validation](HDSTUDIO_VALIDATION.md)).

| Check | Result |
|---|---|
| Random holdout, 40 licensed games (seed 20261205) | **37/40** ok (CHR-ROM 19/20, CHR-RAM 18/20); pre-set bar was 36 |
| Homebrew, 26 ROMs | **24/26** ok (92.3%) |
| Regression suites | 18 of 19 pass (the remaining one is a UI-automation test for a button that became a menu item) |
| Bubble Bobble end to end (import, build, stock check, export) | 0 px differ at frames 300-1500; 1,360 px differ at frames 2100 and 3000 |

Unverified (reported, not hidden): Top Gun - Dual Fighters, DuckTales 2, Ultima - Warriors of Destiny; homebrew `dig` and `golf`.

![Identity test](docs/img/fig-identity.png)
<sub>Fig. 5. Identity test on Bubble Bobble: original (left) and engine-generated pack in stock Mesen at 4x (right). Identical by design: this shows the pipeline, not new art.</sub>

### Reconstruction examples (concept art)

The 4x art below was **generated with ChatGPT by the project author** and loaded through the engine as an HD pack. The engine
finds the poses and places the art; it does not generate it. Left of each pair is the original NES sprite.

<table><tr><td align="center" valign="top"><img src="docs/img/fig-cv-poses.png" width="440"><br><sub>Fig. 6. Castlevania poses: NES (left) and 4x reconstruction (right).</sub></td><td align="center" valign="top"><img src="docs/img/fig-cv-whip.png" width="440"><br><sub>Fig. 7. Whip palettes: original, previous and revised reconstruction.</sub></td></tr></table>

<table><tr><td align="center" valign="top"><img src="docs/img/fig-cv-stage10.png" width="440"><br><sub>Fig. 8. Stage 10, partly reconstructed (skeleton still original).</sub></td><td align="center" valign="top"><img src="docs/img/fig-cv-stage16.png" width="440"><br><sub>Fig. 9. Stage 16.</sub></td></tr></table>


### 5a. Coverage test (H3), 40-game holdout

![Coverage](docs/img/fig-coverage.png)
<sub>Fig. 10. Covered share of non-backdrop pixels, one row per game, one dot per informative frame (dotted line = 99%).</sub>

Method: export the identity pack, invert every colour of every sheet, run unmodified Mesen to frames 300, 900, 2,100, 3,600 and 6,000. A pixel still equal to stock was
not reached by any rule (a missed asset). Backdrop = most common colour of the frame; only frames with at least 5% non-backdrop pixels count. It measures coverage, not misattribution.
Scripts: [`scripts/validation/coverage.py`](scripts/validation/coverage.py), [`run_coverage.py`](scripts/validation/run_coverage.py); raw summary: [`docs/paper/coverage-summary.txt`](docs/paper/coverage-summary.txt).

| Measure | Result |
|---|---|
| Valid frame measurements | 199 of 200 (one failed on a temp-folder permission error) |
| Informative frames / games | 172 frames over 39 games |
| Median coverage | 100%; 114 of 172 frames at 99% or more, 130 at 90% or more, 20 below 50% |
| Games at 99%+ in every informative frame | 19 of 39 (25 at 90%+) |
| CHR-ROM vs CHR-RAM | median 100% vs 99.4%; games with a frame under 50%: 2 of 19 vs 5 of 20 |
| Unmodified pack equal to stock Mesen | 189 of 199 exact, 194 at 99.9%+ |

What this shows, and what it does not: coverage is high in most games, but a minority fail badly, mostly CHR-RAM. Two patterns: *late loss* (Addams Family 100% to 47%, Adventure Island 3, Paris-Dakar), consistent with assets appearing after the 1,800-frame discovery window (cause not verified), and *early persistent loss* (DuckTales about 1-2% from frame 300; Mahjong Club Nagatachou, anp), whose cause is unknown.
**The identity pack is not exact everywhere:** Nobunaga no Yabou matches only 76% of pixels in four frames (Addams Family and Top Gun differ by 0.02%). Neither has been investigated yet, so earlier claims of exact identity in every measured frame are withdrawn.
The 40 games are a holdout; the 1,291-ROM development set is not used for generalisation claims.

## 5b. Related work, in brief

* **Instrumented emulators:** Mappy and MappyLand read NES PPU state to extract maps and track sprites (arXiv:1707.03908). Same observation principle, different goal.
* **HD packs:** Mesen defines the format and records tiles while you play ([docs](https://mesen.ca/docs/hdpacks.html)). Ours adds automatic discovery, pose grouping, an identity test and an agent-facing interface.
* **Asset capture plus AI remastering:** [NVIDIA RTX Remix](https://www.nvidia.com/en-us/geforce/rtx-remix/) captures a classic PC game's assets, enhances them with generative AI and re-injects them, and documents an MCP workflow for agents. Emulators such as Dolphin load community texture packs, many AI-upscaled offline. Our setting is the NES, where assets must first be discovered and verified because the hardware assembles them from tiles.
* This is a short check, not a systematic review. Details in [docs/paper/literature_review.md](docs/paper/literature_review.md).

## 5c. Why retro and homebrew, and why offline art

* Preservation is a recognised concern: a 2023 study cited by Wikipedia estimates about 87% of pre-2010 games are lost or at risk. In November 2026 Nintendo of America advertised a digital-archivist post to organise records of its historical systems (a hiring notice, not a release of games). A verified catalogue of a game's graphics is a preservation record in itself.
* Art is generated **offline** and shipped as a static pack: nothing generative runs while playing, and the run-time cost is loading the pack. Homebrew games are the safest first target because their licences allow sharing the result.
* Engine status: it completes and verifies on about 92% of the games tried and is stable enough to demonstrate the loop on one game. It is alpha: coverage is measured on 40 games (section 5a) and is poor in a minority; art quality and corpus-level behaviour are not yet measured.

## 6. What is not yet established

* Misattribution and long playthroughs: coverage is measured (section 5a) at 5 frames per game, but wrongly changed pixels and whole playthroughs are not. Causes of the failures (DuckTales, Mahjong Club, anp, Pyokotan, Nobunaga identity mismatch) are not yet established.
* Discovery depth: 1,800 frames mostly sees the start of a game; scripted long playthroughs are needed.
* Hard hardware cases: 8x16 sprites, bank switching, mid-frame effects, sprite flicker (the current `unverified` games).
* Art quality: automated check (downscale the 4x art and compare with the original) and a blinded human review.
* Full-library statistics and run-to-run determinism; performance with large packs; end-to-end use of the interface.

## 7. Possible applications (hypotheses, not validated)

The catalogue is a structured, game-independent description of low-resolution pixel art. Possible uses:

* **Preservation and archives:** machine-readable inventories of a game's graphics, comparable across regions and revisions.
* **Remastering and re-release studios:** a faster, lower-risk path to HD versions that keep original gameplay.
* **Retro hardware and FPGA scalers:** HD packs as a standard asset format for upscaling devices.
* **Machine-learning datasets:** paired low-resolution sprites and reconstructions for pixel-art super-resolution research.
* **Game history and education:** cross-game search for reused sprites, palettes and engine families.
* **Accessibility:** alternative high-contrast or colour-blind-friendly skins without touching the ROM.

Each of these needs its own evaluation; none is claimed as a result of this work.

## 8. Running it

Download `RetroArcDoHDStudio-0.10.0-alpha-win-x64.zip` from the releases page. No .NET install is needed. Run
`RetroArcDoHDStudio.exe` (or `Mesen.exe`; the Tools menu opens the Studio). The stock check needs Python with Pillow and numpy.
Details: [HDSTUDIO.md](HDSTUDIO.md) Â· build from source: [COMPILING.md](COMPILING.md) Â·
packaging: `python scripts/hdstudio_package_standalone.py --version 0.10.0-alpha --support DIR --out DIR`.
The distributed package contains no ROMs and no game art.

## 9. Limits and provenance

Alpha software. Engine developed with DeepSeek, then reviewed and extended with Claude, ChatGPT and Codex
([ALGORITHM_PROVENANCE.md](ALGORITHM_PROVENANCE.md)). Upstream MesenCE forbids AI-generated code, so these changes live in this
fork and are not proposed upstream.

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

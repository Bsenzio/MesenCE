# Short literature and prior-art check (2026-12-09)

Scope: quick web search, 5 queries, search-engine summaries only. Not a systematic review. Every item below must be opened and read before it is cited.

## Closest prior art

| Item | What it does | Relation to our work |
|---|---|---|
| Mesen HD Pack Builder + HD pack format (mesen.ca/docs/hdpacks.html) | Format (`hires.txt`, PNG sheets, versioned spec, tile and palette conditions). The built-in builder records tiles while the user plays. | Our output format and the baseline tool. Difference to document: automated discovery without manual play, identity test against stock, asset grouping (poses), catalogue. Need to check how much of that the builder already does. |
| Mappy: Automatic Mapping of NES Games (arXiv 1707.03908, FDG 2017) | Instrumented emulator reads PPU memory; sprite tracking; tile history; level maps. | Same instrumentation idea (observe PPU in an emulator). Different goal (maps/levels, not asset catalogue or HD packs). Must be cited as the main academic precedent. |
| MappyLand (AIIDE) | Rewrite of Mappy; object detection and tracking, tilemaps, room links, no game-specific knowledge. | Same as above; also notes the open problem of moving away from instrumented emulators. |
| Automated Game Design Learning (arXiv 1707.03333) | Uses NES emulation for dynamic analysis and sprite tracking. | Methods lead for sprite tracking. |
| NESdev forum tile-frequency thread (informal) | About 800,000 one/two-colour tiles from 7,080 NES games compared after colour normalisation. | Nearest thing to a cross-game reuse study; informal, not peer reviewed. |
| Pixel-art upscaling: Kopf and Lischinski (depixelizing pixel art); block-size lossless scaling (MDPI Applied Sciences 2025); TU Wien thesis 2024 | Algorithmic upscalers and analysis of CRT effects. | Baselines for any claim about art quality. |
| Qualcomm QRISP (arXiv 2308.01483) | Super-resolution dataset of rasterised game frames. | Not pixel-art sprites, so a dataset of paired NES sprites and reconstructions would not duplicate it. |
| Video game preservation (Wikipedia citing VGHF 2023 study: ~87% of pre-2010 games lost or at risk) | Motivation. | Context for the preservation framing. |

## Added 2026-12-09 (second pass)

| Item | Relation |
|---|---|
| NVIDIA RTX Remix (nvidia.com/en-us/geforce/rtx-remix/; docs.omniverse.nvidia.com ... learning-mcp.html) | Captures classic PC game assets, enhances them with generative AI, re-injects them at run time; documented MCP workflow where an agent replaces a selected asset. Closest in spirit to our proposed loop, but for PC/3D. Must be cited as direct related work. |
| Dolphin emulator custom texture packs | Dump, upscale offline (many AI-upscaled, ESRGAN/Gigapixel), repackage. Establishes offline AI texture packs as common practice. How matching works (hashing) was not confirmed. |
| Nintendo of America digital-archivist job listing, Nov 2026 (GamesRadar, Beebom, Dexerto) | A hiring notice to organise records of historical systems. Not a release of games. Use as context only. |

No MCP server for emulator asset replacement was found in two searches.

## What looks new (to be confirmed)

1. Automatic, verified catalogue of assets per game, with an independent identity test (pack must equal stock Mesen).
2. Content-addressed identity that also covers CHR-RAM games.
3. A corpus-scale (about 1,300 ROMs) analysis of asset reuse across games and revisions: not found as a formal study.

## What is probably not new

* Observing PPU state through an instrumented emulator (Mappy, MappyLand).
* The HD pack format and a tile recorder (Mesen).

## Gaps in this check

* No scholarly paper found on automated graphics asset catalogues for preservation (search engines may simply not index it). Try Google Scholar, ACM DL, IEEE Xplore, iPRES and the Journal on Computing and Cultural Heritage.
* No check yet of HD-pack tooling by the community (forums, GitHub) beyond Mesen's builder.
* Related-work claims in the paper must stay hedged until sources are read.

## Sources

* https://mesen.ca/docs/hdpacks.html
* https://arxiv.org/pdf/1707.03908
* https://ojs.aaai.org/index.php/AIIDE/article/download/18892/18657
* https://arxiv.org/pdf/1707.03333
* https://nesdev.nes.science/f21/t16482.xhtml
* https://www.johanneskopf.de/publications/pixelart/paper/pixel.pdf
* https://www.mdpi.com/2076-3417/16/5/2314
* https://www.cg.tuwien.ac.at/research/publications/2024/wagner-2024-par/wagner-2024-par-thesis.pdf
* https://arxiv.org/pdf/2308.01483
* https://en.wikipedia.org/wiki/Video_game_preservation

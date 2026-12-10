# Reviewer brief

For colleagues reviewing the short paper (`RetroArcDo_HDStudio_short_paper.pdf`) and the engine. Please be critical; nothing here is validated yet beyond the rows marked *measured*.

## The claim in one paragraph

An NES game's graphics can be discovered automatically and stored as a catalogue of assets keyed by hardware identity. Because the base HD pack must be pixel-identical to the original in unmodified Mesen 2.1.1, every later edit is accountable. That catalogue plus verifier is a grounding and safety layer for a human or an LLM agent that generates new art **offline** for a retro or homebrew game. Only the catalogue and the verifier are evaluated. The agent loop is a proposal.

## Measured so far (build 0.10.0-alpha, fingerprint c30f10b6...cf140)

| Item | Result |
|---|---|
| Random holdout, 40 licensed games | 37/40 verified ok (CHR-ROM 19/20, CHR-RAM 18/20) |
| Homebrew, 26 ROMs | 24/26 verified ok |
| Regression suites | 18 of 19 pass |
| Bubble Bobble end to end | 0 px differ at frames 300-1500; 1,360 px at 2100 and 3000 |

## Not measured (please attack these)

1. **Coverage.** The identity test shows nothing broke, not that everything was found. Is the planned colour-shift coverage test (H3) a sound measure?
2. **Verification strength.** About 1,800 frames of scripted input. Is "frames match in stock Mesen" enough to call a pack correct? What would a false pass look like?
3. **Selection of the holdout.** 40 licensed games, one seed. Is the sample size and stratification (CHR-ROM/CHR-RAM only) adequate?
4. **Novelty.** We found Mappy/MappyLand, the Mesen HD pack recorder, NVIDIA RTX Remix (with an MCP agent workflow) and emulator texture packs. Is the NES asset-discovery plus identity-test plus agent-loop combination actually open? What did we miss?
5. **Hypotheses H1-H10** in section 9 of the paper: are they falsifiable, and are the measures well defined?
6. **Art provenance.** The Castlevania images were generated with ChatGPT by the author and are shown only as a manual precursor. Licence and framing concerns?
7. **AI-generated code.** The engine was largely written with AI assistance (DeepSeek, then Claude, ChatGPT, Codex). Is the disclosure adequate?

## How to reproduce

* Package: `RetroArcDoHDStudio-0.10.0-alpha-win-x64.zip` (no .NET install; Python with Pillow and numpy for the stock check).
* One game: `python Tools\alpha.py ROM --out DIR` (discover, identity pack, stock self-check, status JSON).
* Scriptable CLI: `tools/cli/hds.py` (discover, list, preview, screenshot, replace, status, build, verify, export), JSON output.
* Criteria and results: `HDSTUDIO_VALIDATION.md`. Every result names the build fingerprint; never mix builds in one table.

## Known limits

Alpha. Failing or unverified: Top Gun - Dual Fighters, DuckTales 2, Ultima - Warriors of Destiny, homebrew dig and golf. One UI-automation test fails (a button became a menu item). Full-library run (1,317 ROMs, about 50 determinism repeats) is scheduled and not finished.

## Prior-art notes

See `literature_review.md`. It comes from a short web search, not a systematic review; every reference must be verified against the original.

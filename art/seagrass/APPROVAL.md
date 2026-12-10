# Seagrass: approval record

**Status: approved on 2026-12-10 (fourth candidate: water-tinted).** The fourth candidate answers "too bright or saturated, it should get a bit of a tint from the water colour": blade and tip colours are muted (saturation x0.75, brightness x0.92) and pulled 30% toward the sea's blue-teal (40, 100, 105); mean opaque colour went from (46, 115, 43) to (45, 96, 63). Shapes, widths, clumps, alpha and tiling are unchanged. Third candidate (broader blades): The first candidate (scattered tufts) drew the feedback "more dense like clumps that are densest at the centre and thin out towards the edges"; the second (clumps) drew "a bit too detailed" and "a bit broader"; this one answers that: each blade about twice as wide and a bit longer, with fewer blades per tuft and fewer tufts per clump, so a clump reads as a few soft strap leaves. Clump size, count, placement, colours, current and tiling are unchanged. Both textures were approved on 2026-12-10 (seagrass ticket 02).

- **Pieces:** two 512x512 RGBA textures that tile every 8x8 cells at 64 px per cell, drawn like the kelp overlay.
  - Meadow: `Textures/Spearfishing/Terrain/SeagrassOverlay.png`, drawn by `SectionLayer_Seagrass` (translucent at Waves' sea-life render queue, edges faded, deep at 0.7 strength, sways at half kelp's amplitude).
  - Grazed: `Textures/Spearfishing/Terrain/UrchinBarrenSeagrass.png`, for `SectionLayer_UrchinBarrenSeagrass` (ticket 03; not drawn yet). It is the approved urchin-barren look (`art/urchin-barren`, candidate B, the drained floor) applied to the meadow, so it matches the other three grazed floors.
- **Look:** warm-water seagrass seen from above: about eight clumps per tile, each 2-3 cells across, a mat of short broad strap blades (about 7-9 px wide at 64 px per cell, 26-44 px long) at the centre thinning to scattered single blades at a noisy rim, bright mid green with paler tips, bent along the same current as kelp (-28 degrees), over a faint darker bed under each clump, with open sand between clumps. Short because it bends at the base; much shorter than kelp's fronds.
- **Review material (main checkout, ignored):**
  - `work/seagrass/seagrass-sheet-tint.png` (this candidate; `seagrass-sheet-broader.png` is the third, `seagrass-sheet-clumps.png` is the second, `seagrass-sheet.png` the first): reef and olive kelp (approved) beside the meadow and the grazed look, at game scale (32 px per cell) over flat shallow and deep sea fills, with the patch fade. A model, not a capture.
  - `work/seagrass/reef-look-deployed-shallow-seagrass.png`, `-deep-seagrass.png`: in-game stills (RimWorld 1.7 with Waves) of a seagrass meadow meeting a reef block, at the closest zoom; `reef-look-deployed-*-normal.png` and `-close.png` show the neighbouring reef and brown kelp.
  - The grazed look has not been seen in the game yet (ticket 03 draws it); the sheet shows it.
- **Source:** procedural, drawn by `seagrass_art.py` with fixed seeds (meadow: 201-204, clump layout from seed 201's stream; grazed: the urchin script's `drained()` with seed 87, thin 0.6). `python -I art/seagrass/seagrass_art.py <out_dir> [--sheet <sheet.png>]` regenerates both byte for byte. It imports `art/kelp/kelp_art.py` (noise, sheet) and `art/urchin-barren/urchin_barren_art.py` (drained look, urchins). No reference images, and no Waves, Living Waters or vanilla textures were used.
- **Export recipe:** each master is already the game texture's size and tiling and is copied unchanged.
- **Hashes (SHA-256):**
  - `SeagrassOverlay_master512.png` and `SeagrassOverlay.png`: `70005f4ee015e571da9a4b26c309863249c9f611476d9653d5458ef74d1e35b5`
  - `UrchinBarrenSeagrass_master512.png` and `UrchinBarrenSeagrass.png`: `7096a65362ba0436774041a20364d82bdd36ed38ab41887af88454fef785030b`
  - `seagrass_art.py`: see `git log`; its output above is what matters.

## Approval

- [x] Meadow `SeagrassOverlay.png`: approved by the author on 2026-12-10.
- [x] Grazed `UrchinBarrenSeagrass.png`: approved by the author on 2026-12-10.
- **Author's words:** "Approve the art", on the fourth candidate (`work/seagrass/seagrass-sheet-tint.png`, in-game still `reef-look-deployed-shallow-seagrass-tint.png`).

Approval is final: a change to these pixels, the tile size or the colour is a new candidate that needs a new approval.

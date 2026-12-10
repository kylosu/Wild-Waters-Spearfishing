"""Procedural, tileable seagrass overlay and grazed seagrass for Spearfishing (seagrass ticket 02).

Seagrass is the warm-water counterpart of kelp, drawn the same way: a 512x512 RGBA texture covering 8x8 cells (64 px per cell)
that repeats seamlessly, alpha-blended over Waves' water body by a section layer like SectionLayer_Kelp. Colour is what shows
through the water and alpha is how strongly. Unlike kelp it is short: thin strap blades (eelgrass and turtle grass seen from
above), each a third of a cell long and bent along one current direction, bright mid green with paler tips. The blades grow in
round-ish clumps two to three cells across (about eight per tile), each a dense mat at its centre that thins to scattered
single blades at its rim, with open sand between neighbouring clumps and a faint darker patch of floor under each. Clump
centres, their radii and every tuft are placed with wrapped distances and every noise field is periodic, so the left/right and
top/bottom edges match.

Two textures:
- SeagrassOverlay: the meadow.
- UrchinBarrenSeagrass: the meadow grazed bare, built as the approved urchin barren look (art/urchin-barren, candidate B, the
  drained floor): the overlay drained of colour, lightened and thinned over a faint pale wash, with dark urchins. It imports that
  script's own functions, so it matches the other three grazed floors.

The sheet puts the approved reef and olive kelp beside the meadow and its grazed look, tiled at game scale over plain shallow and
deep sea (kelp_art.py's model: sea fills sampled from an in-game capture of Waves' water at noon, the patch-edge fade, deep at
0.7). No game or mod texture is used.

Usage: python -I seagrass_art.py <out_dir> [--sheet <sheet.png>]
Writes SeagrassOverlay_master512.png (the master, also the game texture) and UrchinBarrenSeagrass_master512.png into out_dir.
"""
import importlib.util
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

HERE = Path(__file__).resolve().parent
ART = HERE.parent
N = 512
CURRENT = np.radians(-28)  # the same current as kelp, so the sway reads as one swell


def _load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    sys.modules[name] = module
    spec.loader.exec_module(module)
    return module


kelp_art = _load("kelp_art", ART / "kelp" / "kelp_art.py")
urchin_art = _load("urchin_barren_art", ART / "urchin-barren" / "urchin_barren_art.py")
periodic_noise, smoothstep, to_image = kelp_art.periodic_noise, kelp_art.smoothstep, kelp_art.to_image


def water_tint(rgb):
    """Mute a blade colour and pull it toward the sea's blue-teal, so it reads as seen through water like the reef and kelp."""
    grey = rgb.mean()
    muted = (grey + (rgb - grey) * TINT_SATURATION) * TINT_VALUE
    return muted * (1 - TINT_WATER) + SEA_TEAL * TINT_WATER


TINT_SATURATION, TINT_VALUE, TINT_WATER = 0.75, 0.92, 0.30
SEA_TEAL = np.array([40.0, 100.0, 105.0])


def seagrass_meadow():
    """Clumps of short bent blades: a dense mat at each clump's centre, thinning to single blades at its rim, sand between."""
    rng = np.random.default_rng(201)
    scale = 3
    S = N * scale
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    along = np.array([np.cos(CURRENT), np.sin(CURRENT)])
    across = np.array([-along[1], along[0]])
    hue = smoothstep(-1.2, 1.2, periodic_noise(203, 3, 9))
    edge_noise = periodic_noise(202, 4, 9)  # bends each clump's rim so it is not a circle

    def rot(v, angle):
        c, s = np.cos(angle), np.sin(angle)
        return np.array([v[0] * c - v[1] * s, v[0] * s + v[1] * c])

    def wrapped(d):
        return (d + N / 2) % N - N / 2

    # Clump centres: dart throwing on the torus, at least 125 px apart so rims touch but cores do not.
    centres = []
    while len(centres) < 8:
        c = rng.uniform(0, N, 2)
        if all(np.hypot(*wrapped(c - o)) > 125 for o in centres):
            centres.append(c)
    radii = [rng.uniform(84, 112) for _ in centres]  # about 2-3 cells across at 64 px per cell once the rim noise is applied

    yy, xx = np.mgrid[0:N, 0:N]
    density = np.zeros((N, N))
    tufts = []
    for c, R in zip(centres, radii):
        # Radial falloff of the clump at a point, with the rim pushed in and out by tiling noise.
        def falloff(p):
            d = wrapped(p - c)
            r = np.hypot(*d)
            rim = R * (1 + 0.32 * edge_noise[int(p[1]) % N, int(p[0]) % N])
            return float(np.clip(1 - r / rim, 0, 1)) ** 1.0

        dx, dy = wrapped(xx - c[0]), wrapped(yy - c[1])
        rim_map = R * (1 + 0.32 * edge_noise)
        density = np.maximum(density, np.clip(1 - np.hypot(dx, dy) / rim_map, 0, 1) ** 1.2)
        want = int(R * R / 80)
        got = 0
        while got < want:
            ang = rng.uniform(0, 2 * np.pi)
            r = rng.uniform(0, 1.35 * R) ** 1.0
            p = c + r * np.array([np.cos(ang), np.sin(ang)])
            f = falloff(p)
            if rng.random() < f + 0.06 * (f > 0):
                tufts.append((p % N, f))
                got += 1
    # A very few stray blades on the sand so the gaps are not perfectly bare.
    for _ in range(14):
        p = rng.uniform(0, N, 2)
        if density[int(p[1]), int(p[0])] < 0.05:
            tufts.append((p, 0.0))
    order = rng.permutation(len(tufts))
    for idx in order:
        p, f = tufts[idx]
        h = hue[int(p[1]), int(p[0])]
        root = p * scale
        blades = 1 + int(round(f * rng.uniform(1.0, 2.2)))
        for k in range(blades):
            heading = rot(along, rng.normal(0, 0.5) + (k - blades / 2) * 0.2)
            length = rng.uniform(26, 44) * scale
            bend = rng.normal(0, 0.45)
            t = np.linspace(0, 1, 14)
            # The blade stands from the root and bends over with the current, more towards its tip.
            path = root + np.outer(t * length, heading) + np.outer(np.sin(t * 1.6 + bend) * 0.12 * length * t, across)                 + rng.normal(0, 3 * scale, 2)
            width = rng.uniform(6.5, 9.0) * scale
            base = np.array([rng.uniform(26, 38) + 10 * h, rng.uniform(92, 112) + 14 * h, rng.uniform(34, 46)])
            tip = base * 0.6 + np.array([120, 170, 80]) * 0.4
            base, tip = water_tint(base), water_tint(tip)
            for ox in (-S, 0, S):
                for oy in (-S, 0, S):
                    o = np.array([ox, oy], dtype=float)
                    q = path + o
                    if q[:, 0].max() < -60 or q[:, 0].min() > S + 60 or q[:, 1].max() < -60 or q[:, 1].min() > S + 60:
                        continue
                    for i in range(len(t) - 1):
                        fr = t[i]
                        colour = tuple(int(c) for c in base * (1 - fr ** 2) + tip * fr ** 2) + (235,)
                        w = max(1, int(width * (1 - 0.35 * fr)))
                        draw.line([tuple(q[i]), tuple(q[i + 1])], fill=colour, width=w)
    small = img.resize((N, N), Image.LANCZOS)
    a = np.asarray(small, dtype=float) / 255
    # A faint, darker patch of floor under each clump, so a thinning rim still reads as part of a bed.
    bed = 0.22 * density
    cover = a[..., 3] * 0.92
    alpha = cover + bed * (1 - cover)
    bed_rgb = np.array([0.07, 0.13, 0.07])
    rgb = (a[..., :3] * cover[..., None] + bed_rgb * (bed * (1 - cover))[..., None]) / np.maximum(alpha, 1e-6)[..., None]
    return to_image(rgb, alpha)


def grazed_seagrass(master):
    """The approved drained look (urchin barren candidate B) of the seagrass master: seed 87, thinned to 0.6 like the olive kelp."""
    return urchin_art.drained(master.as_posix() if isinstance(master, Path) else master, 87, 0.6)


def sheet(out_dir, path):
    reef = Image.open(ART / "reef" / "ReefOverlay_master512.png").convert("RGBA")
    olive = Image.open(ART / "kelp" / "KelpOverlayOlive_master512.png").convert("RGBA")
    meadow = Image.open(out_dir / "SeagrassOverlay_master512.png").convert("RGBA")
    grazed = Image.open(out_dir / "UrchinBarrenSeagrass_master512.png").convert("RGBA")
    kelp_art.sheet([("Reef (approved)", reef), ("Olive kelp (approved)", olive), ("Seagrass", meadow),
                    ("Grazed seagrass", grazed)], path,
                    title="Seagrass overlay and grazed look (seagrass ticket 02)")


if __name__ == "__main__":
    out = Path(sys.argv[1])
    out.mkdir(parents=True, exist_ok=True)
    meadow = seagrass_meadow()
    meadow_path = out / "SeagrassOverlay_master512.png"
    meadow.save(meadow_path)
    print(meadow_path)
    # urchin_art.drained reads its master from art/<name>, so point it at the file just written, relative to art/.
    rel = Path(meadow_path).resolve().relative_to(ART).as_posix() if Path(meadow_path).resolve().is_relative_to(ART) else None
    if rel is None:  # an out_dir outside art/: use an absolute path, which Path division keeps
        rel = Path(meadow_path).resolve().as_posix()
    grazed_path = out / "UrchinBarrenSeagrass_master512.png"
    grazed_seagrass(rel).save(grazed_path)
    print(grazed_path)
    if "--sheet" in sys.argv:
        sheet(out, Path(sys.argv[sys.argv.index("--sheet") + 1]))

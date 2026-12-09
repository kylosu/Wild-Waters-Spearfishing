"""Cut the Workshop description's water-mod comparison: the same dive side by side under RimWorld: Waves, Realistic Water and no
water mod, each panel labelled, into docs/images/workshop/spearfishing-water-mods.gif.

Usage:
  python tools/render_water_mods_gif.py

Footage: the preview shot filmed at one spot under each set (`python tools/spear_test.py promo --shot preview --mods default`,
`realistic-water` and `no-waves`; SPEAR_PREVIEW_SPOT pins the spot), cut to work/promo/footage/preview-<set>. Each panel keeps the
frame's left, where the shore and the dive are, and starts just before its diver wades, so the three line up on the wade.
"""
import argparse
import json
import subprocess
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, str(Path(__file__).resolve().parent))
import render_preview as rp  # noqa: E402
from render_workshop_gifs import ffmpeg  # noqa: E402

ROOT = rp.ROOT
FOOTAGE = ROOT / "work" / "promo" / "footage"
OUT = ROOT / "docs" / "images" / "workshop" / "spearfishing-water-mods.gif"
WORK = ROOT / "work" / "water-mods-gif"
PANELS = [("default", "Waves"), ("realistic-water", "Realistic Water"), ("no-waves", "No water mod")]
# Each panel: the share of the 1920x1080 clip's width kept from its left edge, and of its height from the top.
CROP_W, CROP_TOP, CROP_H = 0.34, 0.2, 0.7
PANEL_W, GAP = 424, 6  # composed at twice the 636 px description column
BEFORE_WADE, AFTER_UNDER = 0.3, 1.0


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--font", type=Path, default=rp.DEFAULT_FONT, help="path to RimWordFont.ttf")
    parser.add_argument("--fps", type=int, default=8)
    parser.add_argument("--colors", type=int, default=48)
    args = parser.parse_args()
    marks = {}
    for take, _ in PANELS:
        shot = FOOTAGE / f"preview-{take}" / "shot.json"
        if not shot.is_file():
            sys.exit(f"no footage at {shot.parent}; film it with: python tools/spear_test.py promo --shot preview --mods {take}")
        marks[take] = json.loads(shot.read_text(encoding="utf-8"))["marks"]
    # As long as the slowest diver takes to go under, so every panel shows the whole dive.
    length = max(m["submerged"] - m["wade"] for m in marks.values()) + BEFORE_WADE + AFTER_UNDER
    panel_h = 2 * round(PANEL_W / (CROP_W * 1920) * (CROP_H * 1080) / 2)  # even, as the video filters need
    inputs, chains = [], []
    for i, (take, _) in enumerate(PANELS):
        start = max(0.0, marks[take]["wade"] - BEFORE_WADE)
        inputs += ["-ss", f"{start:.3f}", "-t", f"{length:.3f}", "-i", str(FOOTAGE / f"preview-{take}" / "clip.mp4")]
        chains.append(f"[{i}:v]crop=iw*{CROP_W}:ih*{CROP_H}:0:ih*{CROP_TOP},scale={PANEL_W}:{panel_h}:flags=lanczos,fps={args.fps}[p{i}]")
    WORK.mkdir(parents=True, exist_ok=True)
    labels = WORK / "labels.png"
    width = PANEL_W * 3 + GAP * 2
    layer = Image.new("RGBA", (width, panel_h), (0, 0, 0, 0))
    draw = ImageDraw.Draw(layer)
    font = ImageFont.truetype(str(args.font), 30)
    for i, (_, label) in enumerate(PANELS):
        x = i * (PANEL_W + GAP) + PANEL_W / 2
        draw.text((x, 34), label, font=font, fill=rp.FOAM, anchor="mm", stroke_width=4, stroke_fill=(4, 14, 20))
    layer.save(labels)
    graph = (";".join(chains) + f";[p0]pad={PANEL_W + GAP}:{panel_h}:0:0:color=0x1b2838[q0];[p1]pad={PANEL_W + GAP}:{panel_h}:0:0:color=0x1b2838[q1];"
             f"[q0][q1][p2]hstack=inputs=3[s];[s][3:v]overlay=0:0,scale={width // 2}:-1:flags=lanczos,split[a][b];"
             f"[a]palettegen=max_colors={args.colors}:stats_mode=full[pal];[b][pal]paletteuse=dither=none:diff_mode=rectangle")
    subprocess.run([ffmpeg(), "-v", "error", "-y", *inputs, "-i", str(labels), "-filter_complex", graph, "-loop", "0", str(OUT)],
                   check=True)
    print(f"Wrote {OUT.relative_to(ROOT)} ({OUT.stat().st_size / 1e6:.2f} MB, {length:.1f} s)")


if __name__ == "__main__":
    main()

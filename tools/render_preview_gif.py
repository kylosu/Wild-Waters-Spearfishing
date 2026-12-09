"""Cut the animated Workshop preview: the title and spear-through-fish art over a diver wading in and diving.

Usage:
  python tools/render_preview_gif.py                 # work/preview-gif/preview.gif and its first frame, first-frame.png
  python tools/render_preview_gif.py --fps 6                #  a smaller GIF, if it is over Steam's 1 MB preview limit

Footage comes from `python tools/spear_test.py promo --shot preview` (work/promo/footage/preview/clip.mp4, 1920x1080, the
whole frame, a fixed camera with the shore and the dive in its left sixth). The loop runs from just before the diver wades
in to a moment after they are under. The title and art are drawn by tools/render_preview.py's look H, without its background.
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
SHOT = ROOT / "work" / "promo" / "footage" / "preview"
OUT = ROOT / "work" / "preview-gif"

# The share of the footage's width kept, and where the crop sits as the share of the leftover width to its left. The camera
# frames the shot close (PromoBatch.PreviewSize) with the diver about a sixth in from the left, so the whole frame is kept.
CROP, CROP_AT = 1.0, 0.5
# The loop: from this long before the diver first wades to this long after they are first under.
# Kept short, and the GIF small (360 wide at 10 fps: 6 fps read as choppy, the user 2026-12-08), for Steam's 1 MB preview limit; the footage is never sped up.
BEFORE_WADE, AFTER_UNDER = 0.2, 0.7
LIMIT = 1_000_000


def overlay(font_path):
    """Look H's title and art on a transparent 1280x720 layer, with a light shade under the title so it reads over the surf."""
    layer = Image.new("RGBA", rp.SIZE, (0, 0, 0, 0))
    shade = ImageDraw.Draw(layer)
    for y in range(rp.SIZE[1]):
        t = y / (rp.SIZE[1] - 1)
        a = 140 * max(0.0, 1 - t / 0.32) ** 1.3
        if a >= 1:
            shade.line([(0, y), (rp.SIZE[0], y)], fill=(4, 14, 20, round(a)))
    rp.text(ImageDraw.Draw(layer), (640, 112), "SPEARFISHING", ImageFont.truetype(str(font_path), 112), rp.FOAM, outline=5, max_width=1140)
    art = Image.open(rp.PREVIEW_ART / "spear-through-fish.png").convert("RGBA")
    art = art.crop(art.getbbox())
    rp.place(layer, art, (640, 440))
    return layer


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--font", type=Path, default=rp.DEFAULT_FONT, help="path to RimWordFont.ttf")
    parser.add_argument("--width", type=int, default=360)
    parser.add_argument("--fps", type=int, default=10)
    parser.add_argument("--colors", type=int, default=48)
    args = parser.parse_args()
    clip = SHOT / "clip.mp4"
    if not clip.is_file():
        sys.exit(f"no footage at {clip}; film it with: python tools/spear_test.py promo --shot preview")
    marks = json.loads((SHOT / "shot.json").read_text(encoding="utf-8"))["marks"]
    start = max(0.0, marks["wade"] - BEFORE_WADE)
    length = marks["submerged"] + AFTER_UNDER - start
    OUT.mkdir(parents=True, exist_ok=True)
    layer = OUT / "overlay.png"
    overlay(args.font).save(layer)
    frame = (f"crop=iw*{CROP}:ih*{CROP}:iw*{(1 - CROP) * CROP_AT:.4f}:ih*{(1 - CROP) / 2:.4f},"
             f"scale={rp.SIZE[0]}:{rp.SIZE[1]}:flags=lanczos[bg];[bg][1:v]overlay=0:0")
    first = OUT / "first-frame.png"
    subprocess.run([ffmpeg(), "-v", "error", "-y", "-ss", f"{start:.2f}", "-i", str(clip), "-i", str(layer),
                    "-filter_complex", f"[0:v]{frame}", "-frames:v", "1", str(first)], check=True)
    graph = (f"[0:v]{frame},fps={args.fps},scale={args.width}:-1:flags=lanczos,split[a][b];"
             f"[a]palettegen=max_colors={args.colors}:stats_mode=full[p];[b][p]paletteuse=dither=none:diff_mode=rectangle")
    gif = OUT / "preview.gif"
    subprocess.run([ffmpeg(), "-v", "error", "-y", "-ss", f"{start:.2f}", "-t", f"{length:.2f}", "-i", str(clip), "-i", str(layer),
                    "-filter_complex", graph, "-loop", "0", str(gif)], check=True)
    print(f"Wrote {gif.relative_to(ROOT)} ({gif.stat().st_size / 1e6:.2f} MB, {length:.1f} s) and {first.relative_to(ROOT)}")
    if gif.stat().st_size >= LIMIT:
        print(f"Over Steam's 1 MB preview limit ({LIMIT:,} bytes): try --fps 6 or fewer --colors")


if __name__ == "__main__":
    main()

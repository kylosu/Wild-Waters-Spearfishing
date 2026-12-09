"""Cut the animated Workshop preview with a wave transition: the dive under Waves, a foam line sweeping across into
the same scene under Realistic Water, then a second crest back into the opening Waves frame, so the GIF loops with no cut.

Usage:
  python tools/render_preview_wave.py                 # work/preview-gif/preview-wave.gif and first-frame-wave.png
  python tools/render_preview_wave.py --fps 6 --colors 32   # smaller, if it is over Steam's 1 MB preview limit

Footage: `python tools/spear_test.py promo --shot preview --mods default` and `--mods realistic-water`, filmed at the same spot
(SPEAR_PREVIEW_SPOT pins it when the picks differ), which cut to work/promo/footage/preview-default and preview-realistic-water.
The title and art are tools/render_preview_gif.py's overlay.
"""
import argparse
import json
import math
import subprocess
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

sys.path.insert(0, str(Path(__file__).resolve().parent))
import render_preview as rp  # noqa: E402
import render_preview_gif as rpg  # noqa: E402
from render_workshop_gifs import ffmpeg  # noqa: E402

ROOT = rp.ROOT
FOOTAGE = ROOT / "work" / "promo" / "footage"
OUT = ROOT / "work" / "preview-gif"
WORK = 720, 405  # composed at twice the GIF's width, so the foam's edge is smooth once scaled down
LIMIT = 1_000_000

# The loop on the Waves take's clock: the first crest rolls once both divers are under (crest_1, a moment after the later
# "submerged" mark), and Realistic Water's take is offset so its diver went under at the same moment. Each look holds the
# screen alone for HOLD, so the loop is half Waves and half Realistic Water (the user, 2026-12-09): it opens HOLD before
# crest_1, and the second crest ends on that opening frame. Realistic Water's take runs out about 2 crests and 2 holds after
# its diver goes under, which caps HOLD. Each crest takes CREST to cross, slow enough to read as a wave (0.9 s was too fast).
AFTER_UNDER, HOLD, CREST = 0.25, 1.95, 1.4


def frames(clip, start, length, fps):
    """The clip's frames from start for length seconds, at fps, as RGB arrays at WORK size."""
    w, h = WORK
    raw = subprocess.run([ffmpeg(), "-v", "error", "-ss", f"{max(0.0, start):.3f}", "-t", f"{length + 1 / fps:.3f}", "-i", str(clip),
                          "-vf", f"fps={fps},scale={w}:{h}:flags=lanczos", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
                         capture_output=True, check=True).stdout
    count = len(raw) // (w * h * 3)
    return list(np.frombuffer(raw, np.uint8)[:count * w * h * 3].reshape(count, h, w, 3))


def crest(progress, seed):
    """The mask of the scene the line has passed (255 left of it) and the line's RGBA layer, for a progress of 0 to 1 across
    the frame from left to right. A plain straight line (the user, 2026-12-09): a drawn breaking wave, rolling down to the
    shore or across, read as part of the game. The seed is unused and kept so the two crossings stay distinguishable."""
    w, h = WORK
    eased = 0.5 - 0.5 * math.cos(math.pi * progress)
    x0 = -8 + (w + 16) * eased
    d = np.broadcast_to(np.arange(w)[None, :] - x0, (h, w))  # negative behind (left of) the line
    mask = np.clip(128 - d * 255, 0, 255).astype(np.uint8)
    alpha = np.clip(1.6 - np.abs(d) / 1.5, 0, 1)
    shade = np.exp(-((d - 3) / 4.0) ** 2) * 0.35 * (np.abs(d) > 2)
    layer = np.zeros((h, w, 4), np.uint8)
    layer[..., :3] = np.where(alpha[..., None] > 0, np.array((236, 244, 238)), np.array((4, 14, 20))).astype(np.uint8)
    layer[..., 3] = (np.maximum(alpha, shade) * 245).astype(np.uint8)
    return Image.fromarray(np.ascontiguousarray(mask), "L"), Image.fromarray(layer, "RGBA")


def wipe(old, new, progress, seed):
    mask, foam = crest(progress, seed)
    frame = Image.composite(Image.fromarray(new), Image.fromarray(old), mask).convert("RGBA")
    return Image.alpha_composite(frame, foam).convert("RGB")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--font", type=Path, default=rp.DEFAULT_FONT, help="path to RimWordFont.ttf")
    parser.add_argument("--width", type=int, default=360)
    parser.add_argument("--fps", type=int, default=8)
    parser.add_argument("--colors", type=int, default=40)
    parser.add_argument("--no-title", action="store_true", help="leave the title and art off, to judge the footage")
    args = parser.parse_args()
    takes = {m: FOOTAGE / f"preview-{m}" for m in ("default", "realistic-water")}
    for take in takes.values():
        if not (take / "clip.mp4").is_file():
            sys.exit(f"no footage at {take}; film it with: python tools/spear_test.py promo --shot preview --mods {take.name[8:]}")
    marks = {m: json.loads((t / "shot.json").read_text(encoding="utf-8"))["marks"] for m, t in takes.items()}
    offset = marks["default"]["submerged"] - marks["realistic-water"]["submerged"]
    crest_1 = max(marks["default"]["submerged"], marks["realistic-water"]["submerged"] + offset) + AFTER_UNDER
    fps = args.fps
    first_t = crest_1 - HOLD - CREST
    waves = frames(takes["default"] / "clip.mp4", first_t, crest_1 + CREST - first_t, fps)
    real = frames(takes["realistic-water"] / "clip.mp4", crest_1 - offset, CREST + HOLD + CREST, fps)

    def w_at(t):
        return waves[round((t - first_t) * fps)]

    def r_at(t):
        return real[round((t - (crest_1 - offset)) * fps)]

    n = lambda seconds: round(seconds * fps)  # noqa: E731
    out = []
    start = crest_1 - HOLD
    for i in range(n(HOLD)):
        out.append(Image.fromarray(w_at(start + i / fps)))
    for i in range(n(CREST)):
        t = crest_1 + i / fps
        out.append(wipe(w_at(t), r_at(t - offset), (i + 0.5) / n(CREST), 0.7))
    for i in range(n(HOLD)):
        out.append(Image.fromarray(r_at(crest_1 + CREST + i / fps - offset)))
    for i in range(n(CREST)):
        # The second crest uncovers the Waves take running up to the opening frame, so the next frame is the loop's first.
        out.append(wipe(r_at(crest_1 + CREST + HOLD + i / fps - offset), w_at(start - CREST + i / fps), (i + 0.5) / n(CREST), 2.3))

    OUT.mkdir(parents=True, exist_ok=True)
    seq = OUT / "wave-frames"
    seq.mkdir(exist_ok=True)
    for old in seq.glob("*.png"):
        old.unlink()
    layer = None if args.no_title else rpg.overlay(args.font).resize(WORK, Image.LANCZOS)
    for i, frame in enumerate(out):
        if layer is not None:
            frame = Image.alpha_composite(frame.convert("RGBA"), layer).convert("RGB")
        frame.save(seq / f"{i:04d}.png")
    first = OUT / "first-frame-wave.png"
    Image.open(seq / "0000.png").save(first)
    graph = (f"fps={fps},scale={args.width}:-1:flags=lanczos,split[a][b];"
             f"[a]palettegen=max_colors={args.colors}:stats_mode=full[p];[b][p]paletteuse=dither=none:diff_mode=rectangle")
    gif = OUT / ("preview-wave.gif" if layer is not None else "preview-wave-notitle.gif")
    subprocess.run([ffmpeg(), "-v", "error", "-y", "-framerate", str(fps), "-i", str(seq / "%04d.png"), "-filter_complex", graph,
                    "-loop", "0", str(gif)], check=True)
    print(f"Wrote {gif.relative_to(ROOT)} ({gif.stat().st_size / 1e6:.2f} MB, {len(out) / fps:.1f} s, {len(out)} frames)")
    if gif.stat().st_size >= LIMIT:
        print(f"Over Steam's 1 MB preview limit ({LIMIT:,} bytes): try --fps 8 or fewer --colors")


if __name__ == "__main__":
    main()

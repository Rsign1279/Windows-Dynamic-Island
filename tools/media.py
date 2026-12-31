#!/usr/bin/env python3
"""Turns end-to-end evidence into the pictures in docs/images: cropped screenshots and looping GIFs.

Usage: tools/media.py <evidence folder>    needs Pillow and ffmpeg
Only crops and changes the format; what is on the pictures is what was on the screen.
"""
import pathlib, subprocess, sys, tempfile
from PIL import Image

src, out = pathlib.Path(sys.argv[1]), pathlib.Path(__file__).parent.parent / "docs/images"
out.mkdir(parents=True, exist_ok=True)

shots = {"16-edge-expanded": "music", "31-approval": "approval-card", "32-approval-review": "approval", "33-agents": "agents", "40-usage": "usage",
         "50-clipboard": "clipboard", "61-launcher-search": "launcher", "70-shelf": "shelf", "10-settings": "settings", "30-music-and-agent": "compact"}
for name, target in shots.items():
    if (file := src / f"{name}.png").exists():
        image = Image.open(file).convert("RGB")
        w, h = image.size
        image.crop((0, 0, w, min(h, round(w * 0.62)))).save(out / f"{target}.png", optimize=True)
    else:
        print("missing", file.name)

for name in ("music-expand", "music-next", "approval-review", "file-drop", "hover-home"):
    frames = sorted((src / f"rec-{name}").glob("*.png"))
    if not frames:
        print("missing recording", name)
        continue
    times = [int(f.stem) for f in frames]
    with tempfile.TemporaryDirectory() as tmp:
        # The file names are capture times, so playback keeps the real speed.
        listing = pathlib.Path(tmp, "frames.txt")
        lines = [f"file '{f.resolve()}'\nduration {(b - a) / 1000}" for f, a, b in zip(frames, times, times[1:])]
        listing.write_text("\n".join(lines) + f"\nfile '{frames[-1].resolve()}'\nduration 0.9\nfile '{frames[-1].resolve()}'\n")
        subprocess.run(["ffmpeg", "-y", "-v", "error", "-f", "concat", "-safe", "0", "-i", listing, "-vf",
                        "fps=25,split[a][b];[a]palettegen=max_colors=160[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle",
                        out / f"{name}.gif"], check=True)
for f in sorted(out.iterdir()): print(f"{f.name}: {f.stat().st_size // 1024} KB")

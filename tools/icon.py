"""Draws assets/island.ico: a dark island on a light tile, so it reads on light and dark taskbars. Needs Pillow."""
from pathlib import Path
from PIL import Image, ImageDraw

SCALE = 8


def draw(size):
    n = size * SCALE
    image = Image.new("RGBA", (n, n))
    d = ImageDraw.Draw(image)
    inset = 0 if size <= 20 else n * 0.04
    d.rounded_rectangle((inset, inset, n - 1 - inset, n - 1 - inset), n * 0.23, fill="#F3F4F6")
    # Whole pixels at small sizes keep the edges sharp.
    w, h = round(size * 0.72) * SCALE, max(4, round(size * 0.30)) * SCALE
    x, y = (n - w) // 2 // SCALE * SCALE, (n - h) // 2 // SCALE * SCALE
    d.rounded_rectangle((x, y, x + w - 1, y + h - 1), h / 2, fill="#0A0A0B")
    if size >= 24:  # the artwork and the waveform of the compact island
        r = h * 0.26
        cx, cy = x + h * 0.5, y + h / 2
        d.ellipse((cx - r, cy - r, cx + r, cy + r), fill="#3B82F6")
        bar = max(SCALE, h * 0.09)
        for i, height in enumerate((0.26, 0.5, 0.34)):
            bx = x + w - h * 0.72 + i * bar * 2
            d.rounded_rectangle((bx, cy - h * height / 2, bx + bar, cy + h * height / 2), bar / 2, fill="#FFFFFF")
    return image.resize((size, size), Image.Resampling.LANCZOS)


sizes = (16, 20, 24, 32, 40, 48, 64, 128, 256)
images = [draw(s) for s in sizes]
out = Path(__file__).parent.parent / "assets"
images[-1].save(out / "island.ico", sizes=[(s, s) for s in sizes], append_images=images[:-1])
images[-1].save(out / "island.png")

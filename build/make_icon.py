# Generate MusicHub app icon (multi-size ICO) with pure PIL drawing.
# Light rounded square + cyan-blue music note. No external assets.
import math
from PIL import Image, ImageDraw

S = 256
BGC = (255, 255, 255, 255)      # clean white face
ACCENT = (14, 165, 196, 255)    # brand cyan-blue
ACCENT_D = (10, 132, 158, 255)


def build(size):
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    m = int(size * 0.03)
    r = int(size * 0.22)
    # rounded square background
    d.rounded_rectangle([m, m, size - m, size - m], radius=r, fill=BGC,
                        outline=(214, 231, 237, 255), width=max(1, size // 64))
    # subtle top highlight arc
    pad = int(size * 0.10)
    d.arc([pad, pad, size - pad, size - pad], start=200, end=340,
          fill=(205, 226, 234, 255), width=max(1, size // 96))

    # music note: two heads + stems + connecting beam
    def E(cx, cy, rx, ry, col):
        d.ellipse([cx - rx, cy - ry, cx + rx, cy + ry], fill=col)

    scale = size / 256.0
    head_r = 26 * scale
    # left/right note heads
    hx1, hx2 = 92 * scale, 172 * scale
    hy1, hy2 = 166 * scale, 146 * scale
    E(hx1, hy1, head_r, head_r * 0.72, ACCENT)
    E(hx2, hy2, head_r, head_r * 0.72, ACCENT)
    # stems
    sw = 10 * scale
    top = 74 * scale
    d.rectangle([hx1 + head_r - sw, top, hx1 + head_r, hy1], fill=ACCENT)
    d.rectangle([hx2 + head_r - sw, top - 6 * scale, hx2 + head_r, hy2], fill=ACCENT)
    # beam connecting the two stems (slight slant)
    d.polygon([
        (hx1 + head_r - sw, top),
        (hx2 + head_r, top - 6 * scale),
        (hx2 + head_r, top - 6 * scale + 18 * scale),
        (hx1 + head_r - sw, top + 18 * scale),
    ], fill=ACCENT_D)
    return img


if __name__ == "__main__":
    sizes = [16, 24, 32, 48, 64, 96, 128, 256]
    imgs = [build(s) for s in sizes]
    out = "build/MusicHub.ico"
    imgs[0].save(out, format="ICO", sizes=[(s, s) for s in sizes])
    print("wrote", out)
    build(256).save("build/MusicHub-256.png")
    print("wrote build/MusicHub-256.png")

"""Builds docs/screenshots/hero.png and fonts.png from the raw widget renders."""
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

d = Path(sys.argv[1] if len(sys.argv) > 1 else "docs/screenshots")


def hero():
    ims = [Image.open(d / f"{n}.png").convert("RGBA") for n in ("widget", "widget-lower", "scene-snow")]
    w, h = ims[0].size
    W, H = 2400, h + 192
    bg = Image.new("RGB", (W, H))
    draw = ImageDraw.Draw(bg)
    for y in range(H):
        t = y / H
        draw.line([(0, y), (W, y)], fill=(int(20 + 30 * t), int(40 + 20 * t), int(80 + 40 * (1 - t))))
    bg = bg.convert("RGBA")
    gap = (W - 3 * w) // 4
    for i, im in enumerate(ims):
        x, y = gap + i * (w + gap), (H - h) // 2
        shadow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        s = Image.new("RGBA", im.size, (0, 0, 0, 0))
        s.putalpha(im.split()[3].point(lambda a: int(a * 0.55)))
        shadow.paste(s, (x + 10, y + 24))
        bg.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(22)))
        bg.alpha_composite(im, (x, y))
    bg.resize((W // 2, H // 2), Image.LANCZOS).convert("RGB").save(d / "hero.png")


def fonts():
    keys = ("segoe", "nunito", "outfit", "barlow")
    crops = [Image.open(d / f"font-{k}.png").convert("RGBA").crop((0, 0, 720, 340)) for k in keys]
    strip = Image.new("RGBA", (4 * 720 + 3 * 40, 340), (0, 0, 0, 0))
    for i, c in enumerate(crops):
        strip.alpha_composite(c, (i * 760, 0))
    strip.resize((strip.width // 2, strip.height // 2), Image.LANCZOS).save(d / "fonts.png")


hero()
fonts()

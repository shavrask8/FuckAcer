"""Fuck Acer icon: Windows 11 "speed high" gauge glyph (Segoe Fluent Icons, U+EC4A), white on a dark grey rounded tile.
Small sizes are drawn on their own (glyph rendered at its real pixel size, bigger share of the tile) instead of
shrinking the 1024 px picture, which turned the 16 px tray icon into mush.
Run:  python -I make_icon.py   (Pillow) -> FuckAcer.ico"""
from PIL import Image, ImageDraw, ImageFont

FONT = "C:/Windows/Fonts/SegoeIcons.ttf"
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def tile(size, inset, radius):
    """Rounded tile, drawn 8x and shrunk so the edge is smooth."""
    k = 8
    t = Image.new("RGBA", (size * k, size * k), (0, 0, 0, 0))
    ImageDraw.Draw(t).rounded_rectangle((inset * k, inset * k, (size - inset) * k - 1, (size - inset) * k - 1), radius * k, fill="#3B3B3B")
    return t.resize((size, size), Image.LANCZOS)


def frame(size):
    small = size <= 32
    im = tile(size, 0 if small else size * .06, size * (.2 if small else .22))
    if small:
        # glyph at native size: FreeType hints it onto the pixel grid
        f = ImageFont.truetype(FONT, round(size * .78))
        ImageDraw.Draw(im).text((size / 2, size / 2 + size * .04), "\uEC4A", font=f, fill="#FFFFFF", anchor="mm")
    else:
        k = 4
        g = Image.new("RGBA", (size * k, size * k), (0, 0, 0, 0))
        ImageDraw.Draw(g).text((size * k / 2, size * k / 2), "\uEC4A", font=ImageFont.truetype(FONT, int(size * k * .52)), fill="#FFFFFF", anchor="mm")
        im.alpha_composite(g.resize((size, size), Image.LANCZOS))
    return im


frames = [frame(s) for s in SIZES]
frames[-1].save("FuckAcer.ico", sizes=[(s, s) for s in SIZES], append_images=frames[:-1])
print("ok")

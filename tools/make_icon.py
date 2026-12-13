"""Draws Tray Folder's icons (all sizes), plus an optional preview sheet.

The sign: a folder with three icons in it, the last one in colour. Flat, no plate behind it. Three files:
  app.ico           white folder with a thin grey edge; the exe's icon, which cannot follow the theme
  folder-white.ico  for dark backgrounds
  folder-dark.ico   for light backgrounds
Every size has its own measures in whole pixels, so none of them is a blurred copy of a bigger one.

usage: python make_icon.py OUT_FOLDER [PREVIEW.png]
       python make_icon.py --side OUT.bmp      the picture beside the installer's last page
"""
import os
import sys
from PIL import Image, ImageChops, ImageDraw, ImageFilter

# size: x, y, width, height, tab width, tab height, corner, tile, gap between tiles
MEASURES = {
    16: (0, 1, 15, 13, 7, 2, 2.5, 3, 1),
    20: (0, 1, 20, 17, 9, 3, 3, 4, 2),
    24: (0, 2, 23, 20, 10, 3, 3.5, 5, 2),
    32: (1, 3, 30, 26, 13, 4, 4.5, 6, 3),
    40: (1, 3, 38, 33, 17, 5, 6, 8, 3),
    48: (1, 4, 45, 39, 20, 6, 7, 9, 5),
    64: (2, 6, 60, 52, 27, 8, 9.5, 12, 6),
}
for big in (128, 256):
    MEASURES[big] = tuple(v * big / 64 for v in MEASURES[64])

ACCENT = (255, 107, 87, 255)
WHITE = dict(folder=(255, 255, 255, 255), tile=(31, 42, 68, 255))
DARK = dict(folder=(36, 38, 43, 255), tile=(246, 243, 236, 255))
EDGE = (150, 156, 170, 255)


def render(size, look, edge=False):
    x, y, w, h, tab, tab_h, corner, tile, gap = MEASURES[size]
    k = max(4, 2048 // size)                    # drawn this many times bigger, then averaged down
    n = size * k

    def rounded(d, left, top, width, height, r, fill):
        d.rounded_rectangle([left * k, top * k, (left + width) * k - 1, (top + height) * k - 1], radius=r * k, fill=fill)

    shape = Image.new('L', (n, n), 0)
    d = ImageDraw.Draw(shape)
    rounded(d, x, y + tab_h, w, h - tab_h, corner, 255)
    rounded(d, x, y, tab - tab_h * .5, tab_h * 3, corner * .75, 255)
    slope = [(x + corner, y), (x + tab - tab_h * .5, y), (x + tab + tab_h * .6, y + tab_h),
             (x + tab + tab_h * .6, y + tab_h * 1.6), (x + corner, y + tab_h * 1.6)]
    d.polygon([(a * k, b * k) for a, b in slope], fill=255)
    # blur + cut: rounds the corners where the tab meets the body
    shape = shape.filter(ImageFilter.GaussianBlur(n * .022)).point(lambda v: 255 if v > 127 else 0)

    im = Image.new('RGBA', (n, n), EDGE if edge else look['folder'])
    if edge:
        # Moved by the edge's width in every direction, the common part is the folder inside the edge.
        e, inner = round(max(1, size / 64) * k), shape
        for dx, dy in ((e, 0), (-e, 0), (0, e), (0, -e), (e * 7 // 10, e * 7 // 10), (-e * 7 // 10, e * 7 // 10),
                       (e * 7 // 10, -e * 7 // 10), (-e * 7 // 10, -e * 7 // 10)):
            inner = ImageChops.darker(inner, shifted(shape, dx, dy))
        im.paste(look['folder'], (0, 0), inner)
    im.putalpha(shape)

    d = ImageDraw.Draw(im)
    left, top = x + (w - 3 * tile - 2 * gap) / 2, y + tab_h + (h - tab_h - tile) / 2
    for i in range(3):
        rounded(d, left + i * (tile + gap), top, tile, tile, tile * .3, ACCENT if i == 2 else look['tile'])
    return im.resize((size, size), Image.BOX)


def shifted(m, dx, dy):
    """Moved without wrapping round (ImageChops.offset does)."""
    out = Image.new('L', m.size, 0)
    out.paste(m, (dx, dy))
    return out


def save(path, images):
    images[-1].save(path, format='ICO', sizes=[i.size for i in images], append_images=images[:-1])


def side(path):
    """Twice the 164x314 the page shows, for screens with a bigger scale."""
    im = Image.new('RGBA', (328, 628), DARK['folder'])
    im.alpha_composite(render(128, WHITE), (100, 250))
    im.convert('RGB').quantize(128, dither=Image.Dither.NONE).save(path)


if __name__ == '__main__':
    if sys.argv[1] == '--side':
        side(sys.argv[2])
        sys.exit()
    sets = {name: [render(s, look, edge) for s in MEASURES] for name, look, edge in
            (('app.ico', WHITE, True), ('folder-white.ico', WHITE, False), ('folder-dark.ico', DARK, False))}
    for name, images in sets.items():
        save(os.path.join(sys.argv[1], name), images)
    if len(sys.argv) > 2:
        sheet = Image.new('RGBA', (2 * 540, 3 * 160))
        for col, bg in enumerate([(32, 32, 32, 255), (243, 243, 243, 255)]):
            sheet.paste(bg, (col * 540, 0, col * 540 + 540, 480))
            for row, images in enumerate(sets.values()):
                at = col * 540 + 16
                for i in images[:-1]:
                    sheet.alpha_composite(i, (at, row * 160 + 16))
                    at += i.width + 16
        sheet.save(sys.argv[2])

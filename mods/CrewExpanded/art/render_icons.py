#!/usr/bin/env python3
"""Renders the order icons (art/icons/*.svg) into the game's texture (Content/UI/OrderIcons.png).

Each SVG is one 128x128 cell; the layout below places it in the atlas, and Content/Orders/Orders.xml points at those
cells by sourcerect. Uses the system's librsvg and cairo through ctypes, so it needs no Python packages.
Run from anywhere: python3 art/render_icons.py
"""
import ctypes
import ctypes.util
from pathlib import Path

CELL = 128
COLUMNS = 4
# Atlas order: index = row * COLUMNS + column. Orders.xml's sourcerects depend on it: only ever append.
LAYOUT = [
    "mine_nearby", "mine_minerals", "mine_plants", "clean_stains",
    "sort_storage", "recycle", "recycle_ammo", "recycle_toolfuel",
    "loot_bodies", "mine_all", "recycle_all", "restock_all",
    "cleanup_loose", "cleanup_all",
]

ART = Path(__file__).resolve().parent
OUTPUT = ART.parent / "ContentPackageBuilder" / "Content" / "UI" / "OrderIcons.png"


def load(name, fallback):
    path = ctypes.util.find_library(name) or fallback
    return ctypes.CDLL(path)


cairo = load("cairo", "libcairo.so.2")
rsvg = load("rsvg-2", "librsvg-2.so.2")
cairo.cairo_image_surface_create.restype = ctypes.c_void_p
cairo.cairo_create.restype = ctypes.c_void_p
cairo.cairo_create.argtypes = [ctypes.c_void_p]
cairo.cairo_translate.argtypes = [ctypes.c_void_p, ctypes.c_double, ctypes.c_double]
cairo.cairo_save.argtypes = cairo.cairo_restore.argtypes = cairo.cairo_destroy.argtypes = [ctypes.c_void_p]
cairo.cairo_surface_write_to_png.argtypes = [ctypes.c_void_p, ctypes.c_char_p]
cairo.cairo_surface_destroy.argtypes = [ctypes.c_void_p]
rsvg.rsvg_handle_new_from_data.restype = ctypes.c_void_p
rsvg.rsvg_handle_new_from_data.argtypes = [ctypes.c_char_p, ctypes.c_size_t, ctypes.POINTER(ctypes.c_void_p)]
rsvg.rsvg_handle_render_cairo.argtypes = [ctypes.c_void_p, ctypes.c_void_p]

CAIRO_FORMAT_ARGB32 = 0

# The disc every icon sits on, styled after the game's own command icons (Content/UI/CommandUIAtlas.png): a black disc
# with a light rim, and the glyph in light grey shaded from top to bottom. Glyph files fill with url(#glyph) for the
# subject and url(#detail), a darker grey, for tools and surroundings. The game tints the whole icon with the order's
# colour (multiplied), so these stay greys: a hue drawn here would turn muddy under the tint.
FRAME = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 128 128" width="128" height="128">
  <defs>
    <linearGradient id="rim" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#f2f2f0"/><stop offset="1" stop-color="#7a7a7a"/>
    </linearGradient>
    <radialGradient id="disc" gradientUnits="userSpaceOnUse" cx="64" cy="44" r="70">
      <stop offset="0" stop-color="#1e1e1e"/><stop offset="1" stop-color="#000000"/>
    </radialGradient>
    <linearGradient id="glyph" gradientUnits="userSpaceOnUse" x1="0" y1="26" x2="0" y2="104">
      <stop offset="0" stop-color="#e6e6e4"/><stop offset="1" stop-color="#a2a2a2"/>
    </linearGradient>
    <linearGradient id="detail" gradientUnits="userSpaceOnUse" x1="0" y1="26" x2="0" y2="104">
      <stop offset="0" stop-color="#b4b4b2"/><stop offset="1" stop-color="#7c7c7c"/>
    </linearGradient>
  </defs>
  <circle cx="64" cy="64" r="62.5" fill="#202020"/>
  <circle cx="64" cy="64" r="61" fill="url(#rim)"/>
  <circle cx="64" cy="64" r="54.5" fill="url(#disc)"/>
%s</svg>
"""


def framed(glyph_svg: str) -> bytes:
    """The glyph's content (inside its own <svg> root) on the shared disc."""
    inner = glyph_svg[glyph_svg.index(">", glyph_svg.index("<svg")) + 1:glyph_svg.rindex("</svg>")]
    return (FRAME % inner).encode()


def main():
    rows = (len(LAYOUT) + COLUMNS - 1) // COLUMNS
    surface = cairo.cairo_image_surface_create(CAIRO_FORMAT_ARGB32, COLUMNS * CELL, rows * CELL)
    cr = cairo.cairo_create(surface)
    for index, name in enumerate(LAYOUT):
        data = framed((ART / "icons" / f"{name}.svg").read_text())
        error = ctypes.c_void_p()
        handle = rsvg.rsvg_handle_new_from_data(data, len(data), ctypes.byref(error))
        if not handle:
            raise SystemExit(f"{name}.svg: librsvg could not parse it")
        cairo.cairo_save(cr)
        cairo.cairo_translate(cr, (index % COLUMNS) * CELL, (index // COLUMNS) * CELL)
        if not rsvg.rsvg_handle_render_cairo(handle, cr):
            raise SystemExit(f"{name}.svg: librsvg could not render it")
        cairo.cairo_restore(cr)
        print(f"{name:18} sourcerect=\"{(index % COLUMNS) * CELL},{(index // COLUMNS) * CELL},{CELL},{CELL}\"")
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    cairo.cairo_surface_write_to_png(surface, str(OUTPUT).encode())
    cairo.cairo_destroy(cr)
    cairo.cairo_surface_destroy(surface)
    print(f"wrote {OUTPUT}")


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""Draws EngineerExpanded's interface and open-housing sprites:

  Content/UI/SymptomIcons.png  one row of 64x64 cells. Cells 0-11 show the faulty part itself, one per symptom
                               (a blackened fuse, a corroded terminal, ...), painted like the item sprites; cell 12
                               is the dark disc with a steel ring that goes under every icon, as on the vanilla
                               status icons. The cell order must match SymptomIcons.Kind.
  Content/UI/OpenHousing.png   a vanilla Junction Box and a Power Distributor with the door open. Each is drawn on
                               the pixel grid of the vanilla sprite (the same size and origin, plus room on the
                               right for the door), so the client lays it over the closed box exactly: the vanilla
                               frame stays visible and only the door hole and the swung-out door are new.

Needs python3-cairo and ImageMagick's `convert`. Run from anywhere:
    python3 mods/EngineerExpanded/art/make_ui_sprites.py
It prints the source rects and origins to put into OpenHousingRenderer.cs.
"""
import math
import os
import random
import sys
import tempfile

import cairo

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_item_sprites import cyl, fill, grad, grime, im, line, outline, rgb, rrect, scratches, shade  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
UI = os.path.join(HERE, "..", "ContentPackageBuilder", "Content", "UI")
CELL = 64
SS = 8  # supersampling

# ---------------------------------------------------------------- parts shared by the boxes and the icons
# All take design units; one unit is one pixel of the vanilla box sprite (2 per world pixel).


def fuse_cartridge(ctx, rnd, x, y, w, h, blown=False):
    """A glass cartridge fuse standing upright: brass caps, glass, the fuse wire. Blown: sooted glass, broken wire."""
    cap = h * 0.22
    rrect(ctx, x + w * 0.08, y + cap * 0.8, w * 0.84, h - cap * 1.6, w * 0.15)
    fill(ctx, (0.75, 0.86, 0.88, 0.75) if not blown else (0.16, 0.14, 0.13, 0.95))
    cx = x + w / 2
    if not blown:
        line(ctx, [(cx, y + cap), (cx + w * 0.08, y + h / 2), (cx, y + h - cap)], "#5a524a", max(0.35, w * 0.09))
    else:
        line(ctx, [(cx, y + cap), (cx + w * 0.1, y + h * 0.42)], "#b49a6a", max(0.35, w * 0.09))
        line(ctx, [(cx - w * 0.05, y + h * 0.6), (cx, y + h - cap)], "#b49a6a", max(0.35, w * 0.09))
    rrect(ctx, x + w * 0.08, y + cap * 0.8, w * 0.84, h - cap * 1.6, w * 0.15)
    fill(ctx, grad(x, 0, x + w, 0, [(0, (0, 0, 0, 0.35)), (0.3, (1, 1, 1, 0.45 if not blown else 0.12)),
                                    (0.45, (1, 1, 1, 0.05)), (1, (0, 0, 0, 0.4))]))
    for yy in (y, y + h - cap):
        rrect(ctx, x, yy, w, cap, w * 0.12)
        fill(ctx, cyl(x, 0, x + w, 0, "#a8873e" if not blown else "#8a7038", spec=0.6))


def screw_head(ctx, x, y, r, ang=0.0, col="#b4b9bc"):
    ctx.arc(x, y, r, 0, 2 * math.pi)
    fill(ctx, cyl(x - r, y - r, x + r, y + r, col, spec=0.7))
    dx, dy = math.cos(ang) * r * 0.75, math.sin(ang) * r * 0.75
    line(ctx, [(x - dx, y - dy), (x + dx, y + dy)], "#2a2c2e", r * 0.32, 1, cairo.LINE_CAP_BUTT)


def wire(ctx, pts, col, w):
    """A cable along a smooth path through pts: dark edge, colour, a highlight on top."""
    def path():
        ctx.move_to(*pts[0])
        if len(pts) == 4:
            ctx.curve_to(*pts[1], *pts[2], *pts[3])
        else:
            for p in pts[1:]:
                ctx.line_to(*p)
    ctx.set_line_cap(cairo.LINE_CAP_ROUND)
    ctx.set_line_join(cairo.LINE_JOIN_ROUND)
    for width, c, a in ((w, shade(col, -0.6), 1), (w * 0.66, col, 1), (w * 0.2, shade(col, 0.6), 0.6)):
        path()
        ctx.set_source_rgba(*rgb(c, a))
        ctx.set_line_width(width)
        ctx.stroke()


def breaker(ctx, x, y, w, h, lever="#b3261e"):
    """A DIN-rail circuit breaker: cream body, a lever in the middle."""
    rrect(ctx, x, y, w, h, w * 0.12)
    fill(ctx, cyl(x, 0, x + w, 0, "#d6d1c1", spec=0.3, dark=-0.45))
    rrect(ctx, x + w * 0.25, y + h * 0.36, w * 0.5, h * 0.28, w * 0.08)
    fill(ctx, "#2a2a2a")
    rrect(ctx, x + w * 0.3, y + h * 0.3, w * 0.4, h * 0.2, w * 0.08)
    fill(ctx, cyl(x, 0, x + w, 0, lever, spec=0.5))
    line(ctx, [(x + w * 0.2, y + h * 0.12), (x + w * 0.8, y + h * 0.12)], "#5a564c", h * 0.04, 0.7)


def back_plate(ctx, rnd, x, y, w, h):
    rrect(ctx, x, y, w, h, 2)
    fill(ctx, grad(0, y, 0, y + h, [(0, "#2a2f33"), (0.5, "#353b3f"), (1, "#2c3135")]))


def inner_shadow(ctx, x, y, w, h, depth=9):
    """Shadow cast by the box's frame onto the recess: strong at the top, softer on the sides."""
    ctx.save()
    ctx.rectangle(x, y, w, h)
    ctx.clip()
    ctx.rectangle(x, y, w, h)
    fill(ctx, grad(0, y, 0, y + depth, [(0, (0, 0, 0, 0.8)), (1, (0, 0, 0, 0))]))
    ctx.rectangle(x, y, w, h)
    fill(ctx, grad(x, 0, x + depth * 0.7, 0, [(0, (0, 0, 0, 0.65)), (1, (0, 0, 0, 0))]))
    ctx.rectangle(x, y, w, h)
    fill(ctx, grad(x + w - depth * 0.5, 0, x + w, 0, [(0, (0, 0, 0, 0)), (1, (0, 0, 0, 0.5))]))
    ctx.rectangle(x, y, w, h)
    fill(ctx, grad(0, y + h - depth * 0.4, 0, y + h, [(0, (0, 0, 0, 0)), (1, (0, 0, 0, 0.45))]))
    ctx.restore()


def door(ctx, rnd, hx, top, bottom, width, flare, lamp_box=None):
    """The door swung out towards the viewer on hinges at x=hx: we see its inside, foreshortened. The free edge
    is nearer to us, so it is drawn taller by `flare` at each end."""
    ctx.move_to(hx, top)
    ctx.line_to(hx + width, top - flare)
    ctx.line_to(hx + width, bottom + flare)
    ctx.line_to(hx, bottom)
    ctx.close_path()
    shape = ctx.copy_path()
    fill(ctx, grad(hx, 0, hx + width, 0, [(0, "#4a5054"), (0.35, "#7d8387"), (1, "#a7adb1")]))
    ctx.save()
    ctx.append_path(shape)
    ctx.clip()

    def at(f, y):  # a point on the door, f across from the hinge (0) to the free edge (1), y as at the hinge
        mid = (top + bottom) / 2
        return hx + width * f, mid + (y - mid) * (1 + (flare / ((bottom - top) / 2)) * f)

    # pressed rim of the door's inside
    pts = [at(0.15, top + 5), at(0.85, top + 5), at(0.85, bottom - 5), at(0.15, bottom - 5)]
    ctx.move_to(*pts[0])
    for p in pts[1:]:
        ctx.line_to(*p)
    ctx.close_path()
    ctx.set_source_rgba(0, 0, 0, 0.4)
    ctx.set_line_width(1.2)
    ctx.stroke()
    ctx.move_to(*[v + 0.8 for v in pts[0]])
    ctx.line_to(*[v + 0.8 for v in pts[1]])
    ctx.set_source_rgba(1, 1, 1, 0.2)
    ctx.set_line_width(0.6)
    ctx.stroke()
    # black gasket along the edges that sealed the box
    a, b = at(0.06, top + 2), at(0.06, bottom - 2)
    line(ctx, [a, b], "#151515", 2.2)
    a, b = at(0.94, top + 2), at(0.94, bottom - 2)
    line(ctx, [a, b], "#151515", 2.0)
    # the back of the lamp housing, which sits in the door
    if lamp_box:
        y0, y1 = lamp_box
        p = [at(0.3, y0), at(0.7, y0), at(0.7, y1), at(0.3, y1)]
        ctx.move_to(*p[0])
        for q in p[1:]:
            ctx.line_to(*q)
        ctx.close_path()
        fill(ctx, grad(p[0][0], 0, p[1][0], 0, [(0, "#2a2d30"), (1, "#4a4e52")]))
        wire(ctx, [at(0.5, y1), at(0.5, y1 + 6), at(0.2, y1 + 8), at(0.05, y1 + 14)], "#2b2b2b", 2.0)
    # faded wiring diagram on the door
    sy = bottom - (bottom - top) * 0.32
    p = [at(0.3, sy), at(0.75, sy), at(0.75, sy + 16), at(0.3, sy + 16)]
    ctx.move_to(*p[0])
    for q in p[1:]:
        ctx.line_to(*q)
    ctx.close_path()
    fill(ctx, "#c9c2a8")
    for k in range(4):
        line(ctx, [at(0.35, sy + 3 + k * 3.5), at(0.7, sy + 3 + k * 3.5)], "#5e584a", 0.6, 0.8)
    grime(ctx, rnd, hx, top - flare, width, bottom - top + 2 * flare, 260, ["#000000", "#3a2c1a", "#6a4a30"],
          size=(0.3, 1.4), alpha=(0.05, 0.25))
    scratches(ctx, rnd, hx, top, width, bottom - top, 18, alpha=(0.08, 0.25), length=(1, 4), width=0.3)
    ctx.restore()
    # hinge knuckles on the hinge line
    for y in (top + (bottom - top) * 0.12, top + (bottom - top) * 0.62):
        rrect(ctx, hx - 2.4, y, 4.8, 22, 1.6)
        fill(ctx, cyl(hx - 2.4, 0, hx + 2.4, 0, "#b9bec1", spec=0.6))


# ---------------------------------------------------------------- the open boxes


def soft_shadow(ctx, shape, dx=1.2, dy=1.8, alpha=0.55, steps=5):
    """A soft shadow of `shape` (a function that adds a path) on the plate, cast down and to the right."""
    for k in range(steps):
        f = (k + 1) / steps
        ctx.save()
        ctx.translate(dx * f, dy * f)
        shape()
        ctx.set_source_rgba(0, 0, 0, alpha / steps * (1.6 - f))
        ctx.fill()
        ctx.restore()


def wire_gy(ctx, pts, w):
    """The green/yellow earth conductor."""
    wire(ctx, pts, "#3c8a35", w)
    ctx.save()
    ctx.move_to(*pts[0])
    if len(pts) == 4:
        ctx.curve_to(*pts[1], *pts[2], *pts[3])
    else:
        for q in pts[1:]:
            ctx.line_to(*q)
    ctx.set_dash([w * 1.1, w * 1.1])
    ctx.set_line_cap(cairo.LINE_CAP_BUTT)
    ctx.set_source_rgba(*rgb("#d8c22a"))
    ctx.set_line_width(w * 0.62)
    ctx.stroke()
    ctx.restore()


def duct(ctx, x, y, w, h):
    """Slotted grey PVC wiring duct, lying across the plate, with its cover on."""
    soft_shadow(ctx, lambda: rrect(ctx, x, y, w, h, 0.8))
    rrect(ctx, x, y, w, h, 0.8)
    fill(ctx, cyl(0, y, 0, y + h, "#9a9fa2", spec=0.35, dark=-0.4))
    # the fingers along both edges: dark slots between them
    k = x + 2.2
    while k < x + w - 1.5:
        for yy in (y, y + h - 2.4):
            ctx.rectangle(k, yy, 0.9, 2.4)
            fill(ctx, (0.08, 0.09, 0.1, 0.85))
        k += 3.2
    # the cover clipped on in the middle
    ctx.rectangle(x - 0.2, y + 2.4, w + 0.4, h - 4.8)
    fill(ctx, cyl(0, y + 2.4, 0, y + h - 2.4, "#b3b7b9", spec=0.5, dark=-0.35))


def din_rail(ctx, x, y, w):
    ctx.rectangle(x, y, w, 4.5)
    fill(ctx, cyl(0, y, 0, y + 4.5, "#a9afb3", spec=0.7))
    for k in range(int(w // 9)):
        rrect(ctx, x + 3 + k * 9, y + 1.4, 4, 1.7, 0.8)
        fill(ctx, "#3d4246")


def terminal(ctx, x, y, w, h, col, earth=False):
    """One DIN terminal module: screw clamps top and bottom, a marker tab in the middle."""
    rrect(ctx, x, y, w, h, 0.7)
    fill(ctx, cyl(x, 0, x + w, 0, col, spec=0.35, dark=-0.5))
    if earth:
        for k in range(3):
            ctx.rectangle(x + 0.6, y + 5 + k * 4.2, w - 1.2, 2)
            fill(ctx, (0.85, 0.76, 0.16, 0.9))
    for yy in (y + 2.6, y + h - 2.6):
        ctx.rectangle(x + 0.9, yy - 1.9, w - 1.8, 3.8)
        fill(ctx, (0.06, 0.06, 0.07, 0.9))
        screw_head(ctx, x + w / 2, yy, w * 0.27, 0.7)
    rrect(ctx, x + 0.9, y + h * 0.42, w - 1.8, h * 0.16, 0.4)
    fill(ctx, "#e8e5dc")


def junction_box(ctx, rnd):
    """Vanilla junctionbox, signalcomp.png 264,1,110,176, origin (55, 88). The door filled (10,10)-(100,114) and
    hung on the right; the indicator window sat in it at about x 60-90, y 20-104.

    Inside, laid out like a real sub-distribution board: a row of switchgear on a DIN rail (main switch, three fuse
    holders, the status lamp), a slotted wiring duct, a terminal strip, and the supply cable coming in through a
    gland at the bottom, with the earth bar beside it."""
    hx, hy, hw, hh = 9, 9, 92, 106
    back_plate(ctx, rnd, hx, hy, hw, hh)
    ctx.save()
    ctx.rectangle(hx, hy, hw, hh)
    ctx.clip()

    # galvanised mounting plate, held by a screw in each corner
    px, py, pw, ph = hx + 3.5, hy + 3.5, hw - 7, hh - 7
    soft_shadow(ctx, lambda: rrect(ctx, px, py, pw, ph, 1.5), 1.5, 2.2, 0.7)
    rrect(ctx, px, py, pw, ph, 1.5)
    fill(ctx, grad(px, py, px + pw * 0.6, py + ph, [(0, "#7a8287"), (0.5, "#666e73"), (1, "#545b60")]))
    grime(ctx, rnd, px, py, pw, ph, 900, ["#9aa3a8", "#4a5156", "#8a9297"], size=(0.6, 2.4), alpha=(0.04, 0.12))
    for sx, sy in ((px + 3, py + 3), (px + pw - 3, py + 3), (px + 3, py + ph - 3), (px + pw - 3, py + ph - 3)):
        screw_head(ctx, sx, sy, 1.6, rnd.uniform(0, 3), "#a7adb0")

    # ---- switchgear row
    din_rail(ctx, px + 2, hy + 24, pw - 4)
    # two-pole main switch
    mx, my, mw, mh = hx + 8, hy + 11, 19, 31
    soft_shadow(ctx, lambda: rrect(ctx, mx, my, mw, mh, 1.6))
    rrect(ctx, mx, my, mw, mh, 1.6)
    fill(ctx, cyl(mx, 0, mx + mw, 0, "#dcd7c7", spec=0.3, dark=-0.45))
    line(ctx, [(mx + mw / 2, my + 1), (mx + mw / 2, my + mh - 1)], "#8a8676", 0.35, 0.6)
    rrect(ctx, mx + 3, my + mh * 0.36, mw - 6, mh * 0.28, 1)
    fill(ctx, "#252525")
    rrect(ctx, mx + 3.6, my + mh * 0.3, mw - 7.2, mh * 0.18, 1)
    fill(ctx, cyl(0, my + mh * 0.3, 0, my + mh * 0.48, "#b3261e", spec=0.6))
    rrect(ctx, mx + 4, my + 2.5, mw - 8, 4, 0.5)
    fill(ctx, "#f0ece0")
    line(ctx, [(mx + 5, my + 4.5), (mx + mw - 5, my + 4.5)], "#55524a", 0.45, 0.7)
    for k in range(2):
        screw_head(ctx, mx + 5 + k * 9, my + mh - 3, 1.4, 0.8)
    # three fuse holders with their carriers open to show the cartridges
    for k in range(3):
        x = hx + 31 + k * 14
        soft_shadow(ctx, lambda x=x: rrect(ctx, x, hy + 11, 12, 31, 1.2))
        rrect(ctx, x, hy + 11, 12, 31, 1.2)
        fill(ctx, cyl(x, 0, x + 12, 0, "#d6d1c1", spec=0.3, dark=-0.45))
        rrect(ctx, x + 1.8, hy + 14.5, 8.4, 24, 1)
        fill(ctx, "#2a2724")
        fuse_cartridge(ctx, rnd, x + 3, hy + 15.5, 6, 22)
        screw_head(ctx, x + 6, hy + 12.7, 1.1, 0.3)
        screw_head(ctx, x + 6, hy + 40.3, 1.1, 1.2)
    # status lamp module at the end of the rail; the client lights the lens at (hx+79, hy+20)
    lx = hx + 74
    soft_shadow(ctx, lambda: rrect(ctx, lx, hy + 11, 10, 31, 1.2))
    rrect(ctx, lx, hy + 11, 10, 31, 1.2)
    fill(ctx, cyl(lx, 0, lx + 10, 0, "#3a3d40", spec=0.35, dark=-0.4))
    ctx.arc(hx + 79, hy + 20, 3.6, 0, 2 * math.pi)
    fill(ctx, cyl(hx + 75.4, hy + 16.4, hx + 82.6, hy + 23.6, "#9aa0a4", spec=0.7))
    ctx.arc(hx + 79, hy + 20, 2.7, 0, 2 * math.pi)
    fill(ctx, "#120f0f")
    ctx.arc(hx + 78, hy + 19, 0.8, 0, 2 * math.pi)
    fill(ctx, (1, 1, 1, 0.35))
    rrect(ctx, lx + 2, hy + 30, 6, 3, 0.4)
    fill(ctx, "#e8e5dc")

    # wires from the switchgear down into the duct
    feeds = [(hx + 12.5, "#a8261c"), (hx + 22.5, "#2c5f9e"), (hx + 37, "#1e1e1e"), (hx + 51, "#5a3a22"),
             (hx + 65, "#6e6e6e"), (hx + 79, "#1e1e1e")]
    for x, col in feeds:
        wire(ctx, [(x, hy + 41), (x, hy + 48)], col, 2.6)
    duct(ctx, px + 1, hy + 46, pw - 2, 10)

    # ---- terminal strip, fed from the duct
    din_rail(ctx, px + 2, hy + 71, pw - 4)
    cols = ["#9a9d9c"] * 5 + ["#3e6fb0", "#3c8a35", "#3c8a35"]
    tx0, tw, ty, th = hx + 12, 7.6, hy + 62, 22
    for k, col in enumerate(cols):
        wcol = ["#a8261c", "#1e1e1e", "#5a3a22", "#6e6e6e", "#1e1e1e", "#2c5f9e", None, None][k]
        x = tx0 + k * (tw + 0.6) + tw / 2
        if wcol:
            wire(ctx, [(x, hy + 55), (x, hy + 63)], wcol, 2.4)
        else:
            wire_gy(ctx, [(x, hy + 55), (x, hy + 63)], 2.4)
    soft_shadow(ctx, lambda: rrect(ctx, tx0, ty, len(cols) * (tw + 0.6), th, 0.8))
    for k, col in enumerate(cols):
        terminal(ctx, tx0 + k * (tw + 0.6), ty, tw, th, col, earth=k >= 6)
    ex = tx0 + len(cols) * (tw + 0.6) + 0.4
    rrect(ctx, ex, ty - 1, 3, th + 2, 0.6)  # end stop
    fill(ctx, cyl(ex, 0, ex + 3, 0, "#5b5f62", spec=0.4))
    rrect(ctx, tx0, ty - 4.5, len(cols) * (tw + 0.6), 3, 0.4)  # marker strip
    fill(ctx, "#ece9de")
    for k in range(len(cols)):
        line(ctx, [(tx0 + k * (tw + 0.6) + 2.4, ty - 3), (tx0 + k * (tw + 0.6) + 5.2, ty - 3)], "#3a3a3a", 0.5, 0.7)

    # ---- the supply cable: black sheath up through the gland, stripped, the cores fanned out to the terminals
    gx, gy = hx + 42, hy + 100
    cores = [(0, "#a8261c"), (1, "#1e1e1e"), (2, "#5a3a22"), (3, "#6e6e6e"), (5, "#2c5f9e"), (6, None)]
    for n, (k, col) in enumerate(cores):
        x = tx0 + k * (tw + 0.6) + tw / 2
        ex_ = gx - 3.2 + n * 1.3
        pts = [(x, hy + 83), (x, hy + 90), (ex_, hy + 86), (ex_, hy + 93)]
        if col:
            wire(ctx, pts, col, 2.3)
        else:
            wire_gy(ctx, pts, 2.3)
    soft_shadow(ctx, lambda: rrect(ctx, gx - 5, hy + 91, 10, 20, 2))
    rrect(ctx, gx - 5, hy + 91, 10, 16, 2.5)
    fill(ctx, cyl(gx - 5, 0, gx + 5, 0, "#2a2a2a", spec=0.35))
    rrect(ctx, gx - 8, gy, 16, 6, 1.2)  # gland nut
    fill(ctx, cyl(0, gy, 0, gy + 6, "#8e9396", spec=0.6))
    for k in range(4):
        line(ctx, [(gx - 6 + k * 4, gy + 0.5), (gx - 6 + k * 4, gy + 5.5)], "#4a4e52", 0.4, 0.7)
    # earth bar, bottom right under the earth terminals, with the strip's earth on it
    bx, by = hx + 58, hy + 94
    soft_shadow(ctx, lambda: rrect(ctx, bx, by, 24, 5, 1))
    for sx in (bx + 1, bx + 20):
        rrect(ctx, sx, by - 1, 3, 7, 0.6)
        fill(ctx, "#2a2c2e")
    rrect(ctx, bx, by, 24, 5, 1)
    fill(ctx, cyl(0, by, 0, by + 5, "#c48a45", spec=0.7))
    for k in range(4):
        screw_head(ctx, bx + 4 + k * 5.4, by + 2.5, 1.5, k * 0.9, "#c9a24a")
    x7 = tx0 + 7 * (tw + 0.6) + tw / 2
    wire_gy(ctx, [(x7, hy + 83), (x7, hy + 88), (bx + 19.2, by - 3), (bx + 19.2, by + 2.5)], 2.2)
    # warning sticker, bottom left
    sx, sy = hx + 9, hy + 89
    rrect(ctx, sx, sy, 18, 13, 0.8)
    fill(ctx, "#e2c12a")
    ctx.move_to(sx + 9, sy + 2)
    ctx.line_to(sx + 15.5, sy + 11)
    ctx.line_to(sx + 2.5, sy + 11)
    ctx.close_path()
    ctx.set_source_rgba(*rgb("#1a1a1a"))
    ctx.set_line_width(0.9)
    ctx.stroke()
    line(ctx, [(sx + 9.6, sy + 4.6), (sx + 8, sy + 7.6), (sx + 10, sy + 7.4), (sx + 8.4, sy + 10)], "#1a1a1a", 0.7)
    grime(ctx, rnd, sx, sy, 18, 13, 40, ["#6a4a30", "#000000"], size=(0.2, 0.8), alpha=(0.05, 0.2))

    # dust and soot gathered over the years, heaviest low down
    grime(ctx, rnd, hx, hy, hw, hh, 500, ["#000000", "#2a2016", "#4a3a26"], size=(0.2, 1.2), alpha=(0.03, 0.16))
    ctx.rectangle(hx, hy + hh * 0.6, hw, hh * 0.4)
    fill(ctx, grad(0, hy + hh * 0.6, 0, hy + hh, [(0, (0.1, 0.07, 0.04, 0)), (1, (0.1, 0.07, 0.04, 0.25))]))
    ctx.restore()
    inner_shadow(ctx, hx, hy, hw, hh, 11)
    door(ctx, rnd, hx + hw, hy - 1, hy + hh + 1, 24, 6, lamp_box=(hy + 12, hy + 92))
    return {"size": (140, 176), "origin": (55, 88), "lamp": (hx + 79, hy + 20)}


def power_distributor(ctx, rnd):
    """Vanilla powerdistributor, PowerDistributor.png 0,0,112,128, origin (56, 64). Its face filled roughly
    (11,9)-(101,106) inside the orange frame; drawn hung on the right like the Junction Box."""
    hx, hy, hw, hh = 11, 9, 90, 97
    back_plate(ctx, rnd, hx, hy, hw, hh)
    ctx.save()
    ctx.rectangle(hx, hy, hw, hh)
    ctx.clip()
    rrect(ctx, hx + 4, hy + 4, hw - 8, hh - 8, 2)
    fill(ctx, grad(0, hy, 0, hy + hh, [(0, "#5b6266"), (1, "#454b4f")]))
    grime(ctx, rnd, hx, hy, hw, hh, 450, ["#000000", "#3a2c1a", "#5a4a30"], size=(0.3, 1.5), alpha=(0.04, 0.2))
    # three heavy busbars across the top
    for k, col in enumerate(("#b8743e", "#b8743e", "#9aa0a4")):
        rrect(ctx, hx + 6, hy + 8 + k * 7, hw - 12, 5, 1)
        fill(ctx, cyl(0, hy + 8 + k * 7, 0, hy + 13 + k * 7, col, spec=0.6))
    # a row of eight breakers, one per outgoing line
    ctx.rectangle(hx + 5, hy + 44, hw - 10, 5)
    fill(ctx, cyl(0, hy + 44, 0, hy + 49, "#9aa0a4", spec=0.6))
    for k in range(8):
        breaker(ctx, hx + 7 + k * 10, hy + 33, 9, 26, "#b3261e" if k % 3 else "#2c5f9e")
        wire(ctx, [(hx + 11.5 + k * 10, hy + 28), (hx + 11.5 + k * 10, hy + 33)], "#a8261c", 2.2)
    # outgoing cables bundled and dropping through the bottom
    cols = ("#1e1e1e", "#2c5f9e", "#a8261c", "#1e1e1e", "#6f8f3a", "#1e1e1e", "#c99a2a", "#2c5f9e")
    for k in range(8):
        x = hx + 11.5 + k * 10
        wire(ctx, [(x, hy + 59), (x, hy + 72), (hx + 30 + k * 4, hy + 76), (hx + 30 + k * 4, hy + 97)], cols[k], 3.0)
    rrect(ctx, hx + 26, hy + 86, 38, 7, 1.5)
    fill(ctx, cyl(0, hy + 86, 0, hy + 93, "#3a3c3e", spec=0.35))
    # status lamp module
    rrect(ctx, hx + 70, hy + 64, 12, 14, 1.2)
    fill(ctx, cyl(hx + 70, 0, hx + 82, 0, "#3a3d40", spec=0.3))
    ctx.arc(hx + 76, hy + 71, 3.2, 0, 2 * math.pi)
    fill(ctx, "#111111")
    ctx.restore()
    inner_shadow(ctx, hx, hy, hw, hh, 10)
    door(ctx, rnd, hx + hw, hy - 1, hy + hh + 1, 24, 6)
    return {"size": (142, 128), "origin": (56, 64), "lamp": (hx + 76, hy + 71)}


BOXES = [("junctionbox", junction_box), ("powerdistributor", power_distributor)]

# ---------------------------------------------------------------- symptom icons
# Each shows the faulty part as the player sees it in the open box, in colour, inside the disc (radius about 23
# around (32, 32)). Shapes are big and contrasted, because the icon is shown at about 30 px.

C = 32


def i_housing_open(ctx, rnd):
    # a small Junction Box with its door swung open
    rrect(ctx, 14, 14, 26, 36, 2)
    fill(ctx, cyl(14, 0, 40, 0, "#9aa0a4", spec=0.5))
    rrect(ctx, 17, 17, 20, 30, 1)
    fill(ctx, "#20262a")
    for k in range(3):
        rrect(ctx, 19 + k * 6, 20, 4, 10, 0.6)
        fill(ctx, "#d6d1c1")
    rrect(ctx, 18.5, 34, 17, 3, 0.6)
    fill(ctx, "#b8743e")
    for x, col in ((22, "#c0392b"), (27, "#2c6fbe"), (32, "#e0b030")):
        line(ctx, [(x, 37), (x, 46)], col, 1.6)
    ctx.move_to(40, 15)
    ctx.line_to(51, 11)
    ctx.line_to(51, 53)
    ctx.line_to(40, 49)
    ctx.close_path()
    fill(ctx, grad(40, 0, 51, 0, [(0, "#5a6064"), (1, "#b4babd")]))
    ctx.move_to(44, 26)
    ctx.line_to(48, 25)
    ctx.line_to(48, 33)
    ctx.line_to(44, 33)
    ctx.close_path()
    fill(ctx, "#e8b820")


def i_moisture(ctx, rnd):
    # water dripping onto a copper busbar, a puddle under it
    rrect(ctx, 12, 38, 40, 7, 1.5)
    fill(ctx, cyl(0, 38, 0, 45, "#b8743e", spec=0.6))
    for x in (20, 44):
        ctx.arc(x, 41.5, 1.8, 0, 2 * math.pi)
        fill(ctx, "#5a3a20")

    def drop(x, y, s):
        ctx.move_to(x, y - 9 * s)
        ctx.curve_to(x + 3 * s, y - 4 * s, x + 6 * s, y - 1 * s, x + 6 * s, y + 2 * s)
        ctx.curve_to(x + 6 * s, y + 6 * s, x + 3 * s, y + 8 * s, x, y + 8 * s)
        ctx.curve_to(x - 3 * s, y + 8 * s, x - 6 * s, y + 6 * s, x - 6 * s, y + 2 * s)
        ctx.curve_to(x - 6 * s, y - 1 * s, x - 3 * s, y - 4 * s, x, y - 9 * s)
        ctx.close_path()
        fill(ctx, grad(x - 6 * s, y - 9 * s, x + 6 * s, y + 8 * s, [(0, "#bfe8ff"), (0.45, "#3fa0e0"), (1, "#145a9a")]))
        ctx.arc(x - 2.2 * s, y + 1 * s, 1.6 * s, 0, 2 * math.pi)
        fill(ctx, (1, 1, 1, 0.75))
    drop(30, 22, 1.3)
    drop(43, 28, 0.7)
    # wet sheen and puddle running off the bar
    ctx.save()
    ctx.translate(30, 47.5)
    ctx.scale(14, 2.6)
    ctx.arc(0, 0, 1, 0, 2 * math.pi)
    ctx.restore()
    fill(ctx, (0.25, 0.6, 0.9, 0.85))
    line(ctx, [(16, 39), (40, 39)], "#bfe8ff", 0.9, 0.7)


def i_corrosion(ctx, rnd):
    # a terminal screw and wire lug crusted with green-white verdigris
    rrect(ctx, 12, 30, 40, 14, 2)
    fill(ctx, cyl(0, 30, 0, 44, "#5d6064", spec=0.4))
    ctx.arc(C, 37, 9.5, 0, 2 * math.pi)
    fill(ctx, cyl(C - 9.5, 27.5, C + 9.5, 46.5, "#c9a24a", spec=0.6))
    wire(ctx, [(C, 37), (C, 26), (C - 2, 20), (C - 2, 12)], "#a8261c", 5.0)
    screw_head(ctx, C, 37, 5.2, 0.7, "#b48a3a")
    for _ in range(16):
        a = rnd.uniform(0, 2 * math.pi)
        r = rnd.uniform(4, 12)
        x, y = C + math.cos(a) * r, 37 + math.sin(a) * r * 0.75
        rr = rnd.uniform(1.8, 3.6)
        ctx.arc(x, y, rr, 0, 2 * math.pi)
        fill(ctx, rnd.choice(["#4fbf8f", "#7fd8a8", "#2f9f78", "#d8f0e0"]))
    for _ in range(10):
        a = rnd.uniform(0, 2 * math.pi)
        x, y = C + math.cos(a) * rnd.uniform(2, 9), 37 + math.sin(a) * rnd.uniform(2, 7)
        ctx.arc(x, y, rnd.uniform(0.6, 1.2), 0, 2 * math.pi)
        fill(ctx, (1, 1, 1, 0.7))


def i_blown_fuse(ctx, rnd):
    # the fuse cartridge sooted black inside, wire broken, in the flash of blowing, with a wisp of smoke
    ctx.move_to(C - 2, 13)
    for k in range(1, 16):
        a = -math.pi / 2 + k * math.pi / 8
        r = 21 if k % 2 == 0 else 11
        ctx.line_to(C - 2 + math.cos(a) * r, 36 + math.sin(a) * r * 0.95 - 13 + 13)
    ctx.close_path()
    fill(ctx, grad(0, 14, 0, 58, [(0, "#ffe680"), (1, "#ff7a20")]))
    ctx.save()
    ctx.translate(C - 2, 36)
    ctx.rotate(math.radians(-35))
    fuse_cartridge(ctx, rnd, -6.5, -17, 13, 34, blown=True)
    ctx.restore()
    for k, (x, y, r) in enumerate(((40, 20, 4.2), (44, 15, 3.4), (47, 10, 2.6))):
        ctx.arc(x, y, r, 0, 2 * math.pi)
        fill(ctx, (0.55, 0.55, 0.55, 0.75 - k * 0.15))
    # spark at the break
    ctx.move_to(C - 2, 30)
    for dx, dy in ((4, 4), (-2, 1), (5, 6), (-4, -1), (2, -3)):
        x, y = ctx.get_current_point()
        ctx.line_to(x + dx, y + dy)
    ctx.set_source_rgba(*rgb("#ffe080"))
    ctx.set_line_width(1.4)
    ctx.stroke()


def i_wire_bypass(ctx, rnd):
    # a fuse holder with a bare copper wire twisted across it in place of the fuse
    rrect(ctx, 22, 14, 20, 36, 2)
    fill(ctx, cyl(22, 0, 42, 0, "#d6d1c1", spec=0.3, dark=-0.45))
    for y in (16, 42):
        rrect(ctx, 26, y, 12, 6, 1)
        fill(ctx, cyl(26, 0, 38, 0, "#a8873e", spec=0.6))
    rrect(ctx, 28, 23, 8, 18, 1)
    fill(ctx, "#1e2224")
    ctx.move_to(32, 19)
    ctx.curve_to(12, 22, 12, 40, 32, 45)
    ctx.set_line_cap(cairo.LINE_CAP_ROUND)
    for w, col in ((3.6, "#5a3418"), (2.4, "#d08848"), (0.8, "#ffd0a0")):
        ctx.move_to(32, 19)
        ctx.curve_to(10, 22, 10, 41, 32, 45)
        ctx.set_source_rgba(*rgb(col))
        ctx.set_line_width(w)
        ctx.stroke()
    for y in (19, 45):
        ctx.arc(32, y, 2.4, 0, 2 * math.pi)
        fill(ctx, "#d08848")


def i_loose_terminal(ctx, rnd):
    # a screw backed half out of the terminal, the wire end slipping loose, with motion marks
    rrect(ctx, 10, 34, 44, 14, 2)
    fill(ctx, cyl(0, 34, 0, 48, "#5d6064", spec=0.4))
    rrect(ctx, 26, 14, 12, 22, 1)
    fill(ctx, cyl(26, 0, 38, 0, "#c9ccce", spec=0.6))
    for y in range(17, 35, 3):
        line(ctx, [(26, y), (38, y + 1.5)], "#6a6e72", 0.9)
    rrect(ctx, 21, 9, 22, 7, 2)
    fill(ctx, cyl(0, 9, 0, 16, "#c9ccce", spec=0.7))
    line(ctx, [(26, 12.5), (38, 12.5)], "#2a2c2e", 1.6)
    wire(ctx, [(54, 42), (46, 42), (40, 46), (35, 52)], "#2c6fbe", 5.5)
    ctx.arc(35, 52, 2.4, 0, 2 * math.pi)
    fill(ctx, "#d08848")
    ctx.set_line_cap(cairo.LINE_CAP_ROUND)
    for k, x in enumerate((16, 48)):
        s = -1 if k == 0 else 1
        line(ctx, [(x, 13), (x + s * 3, 17), (x, 21)], "#ffd050", 2.0)


def i_capacitor_ripple(ctx, rnd):
    # the capacitor with its vent bulged, and an unsteady voltage trace beside it
    rrect(ctx, 14, 18, 18, 26, 2)
    fill(ctx, cyl(14, 0, 32, 0, "#26365e", spec=0.45))
    ctx.rectangle(26, 18, 4, 26)
    fill(ctx, grad(26, 0, 30, 0, [(0, "#8b93a8"), (0.5, "#c4cad8"), (1, "#7b8398")]))
    ctx.save()
    ctx.translate(23, 18)
    ctx.scale(9, 4.5)
    ctx.arc(0, -0.2, 1, math.pi, 2 * math.pi)
    ctx.restore()
    fill(ctx, grad(14, 0, 32, 0, [(0, "#8d949a"), (0.4, "#e4e8ea"), (1, "#7d848a")]))
    line(ctx, [(19, 16), (27, 16)], "#5a6066", 0.9)
    for x in (19, 27):
        line(ctx, [(x, 44), (x, 52)], "#a0a6aa", 1.6, 1, cairo.LINE_CAP_BUTT)
    ctx.set_line_cap(cairo.LINE_CAP_ROUND)
    ctx.set_line_join(cairo.LINE_JOIN_ROUND)
    pts = [(35, 32), (38, 24), (41, 40), (44, 21), (47, 43), (50, 27), (53, 34)]
    for w, col in ((4.0, "#3a2a00"), (2.2, "#ffd84a")):
        ctx.move_to(*pts[0])
        for p in pts[1:]:
            ctx.line_to(*p)
        ctx.set_source_rgba(*rgb(col))
        ctx.set_line_width(w)
        ctx.stroke()


def i_scorched(ctx, rnd):
    # a red wire whose insulation is charred black in the middle, with a small flame
    wire(ctx, [(10, 42), (22, 44), (42, 44), (54, 40)], "#a8261c", 8.0)
    for _ in range(26):
        x, y = rnd.uniform(24, 40), rnd.uniform(40, 48)
        ctx.arc(x, y, rnd.uniform(1.2, 3.2), 0, 2 * math.pi)
        fill(ctx, rnd.choice(["#141210", "#2a1a10", "#3a2414"]))
    line(ctx, [(28, 44), (36, 44)], "#d08848", 1.6)
    ctx.move_to(C, 14)
    ctx.curve_to(C + 3, 20, C + 10, 24, C + 9, 32)
    ctx.curve_to(C + 8.5, 37, C + 4, 40, C, 40)
    ctx.curve_to(C - 4.5, 40, C - 9, 37, C - 9, 32)
    ctx.curve_to(C - 9, 27, C - 5, 25, C - 3.5, 20)
    ctx.curve_to(C - 1.5, 24, C - 0.5, 26, C - 1.5, 29)
    ctx.curve_to(C + 2.5, 25, C + 1.5, 19, C, 14)
    ctx.close_path()
    fill(ctx, grad(0, 14, 0, 40, [(0, "#ffd060"), (0.5, "#ff8a20"), (1, "#d03a10")]))
    ctx.move_to(C, 27)
    ctx.curve_to(C + 4.5, 31, C + 4, 38, C, 38)
    ctx.curve_to(C - 4, 38, C - 4.5, 33, C - 2, 30)
    ctx.close_path()
    fill(ctx, "#fff2b0")


def i_tape_patch(ctx, rnd):
    # a wire with black tape wound round a damaged stretch
    wire(ctx, [(10, 44), (22, 40), (42, 36), (54, 30)], "#a8261c", 7.0)
    ctx.save()
    ctx.translate(C, 38)
    ctx.rotate(math.radians(-16))
    rrect(ctx, -10, -6, 20, 12, 2.5)
    fill(ctx, cyl(0, -6, 0, 6, "#2a2c30", spec=0.35))
    for x in (-6, -1, 4):
        line(ctx, [(x, -6), (x + 3, 6)], "#0e0e10", 0.8)
    ctx.restore()
    # the roll it came from
    ctx.arc(22, 20, 8, 0, 2 * math.pi)
    fill(ctx, cyl(14, 12, 30, 28, "#2a2c30", spec=0.35))
    ctx.arc(22, 20, 3.5, 0, 2 * math.pi)
    fill(ctx, "#a8875a")
    ctx.arc(22, 20, 2, 0, 2 * math.pi)
    fill(ctx, "#0a0a0a")


def i_fried_board(ctx, rnd):
    # a green circuit board with a burnt-out chip, scorch mark and smoke
    rrect(ctx, 11, 20, 42, 30, 2)
    fill(ctx, grad(11, 20, 53, 50, [(0, "#3a9a4a"), (1, "#1e6a30")]))
    for y in (25, 31, 43):
        line(ctx, [(12, y), (22, y), (25, y + 3)], "#c9a24a", 0.9)
    rrect(ctx, 26, 27, 16, 16, 1.5)
    fill(ctx, "#1e1e1e")
    for k in range(4):
        for x0, y0, x1, y1 in ((28 + k * 4, 25, 28 + k * 4, 27), (28 + k * 4, 43, 28 + k * 4, 45)):
            line(ctx, [(x0, y0), (x1, y1)], "#c0c4c6", 1.0, 1, cairo.LINE_CAP_BUTT)
    g = cairo.RadialGradient(36, 34, 1, 36, 34, 13)
    g.add_color_stop_rgba(0, 0.05, 0.03, 0.02, 0.95)
    g.add_color_stop_rgba(0.6, 0.15, 0.1, 0.05, 0.6)
    g.add_color_stop_rgba(1, 0.2, 0.15, 0.05, 0.0)
    ctx.arc(36, 34, 13, 0, 2 * math.pi)
    ctx.set_source(g)
    ctx.fill()
    line(ctx, [(30, 30), (35, 35), (33, 38), (39, 42)], "#ff7a20", 1.2)
    for k, (x, y, r) in enumerate(((38, 19, 4.4), (42, 13, 3.4), (45, 9, 2.4))):
        ctx.arc(x, y, r, 0, 2 * math.pi)
        fill(ctx, (0.55, 0.55, 0.55, 0.8 - k * 0.18))


def i_fine_tuned(ctx, rnd):
    # a screwdriver blade on an adjustment screw, with a sparkle: set just right
    teeth = 9
    ctx.new_path()
    for k in range(teeth * 2):
        a0, a1 = (k / (teeth * 2)) * 2 * math.pi, ((k + 1) / (teeth * 2)) * 2 * math.pi
        ctx.arc(28, 38, 12 if k % 2 == 0 else 9.5, a0, a1)
    ctx.close_path()
    fill(ctx, cyl(16, 26, 40, 50, "#c9a24a", spec=0.6))
    ctx.arc(28, 38, 4, 0, 2 * math.pi)
    fill(ctx, "#3a2a10")
    ctx.save()
    ctx.translate(28, 38)
    ctx.rotate(math.radians(-50))
    rrect(ctx, 6, -1.6, 14, 3.2, 0.8)
    fill(ctx, cyl(0, -1.6, 0, 1.6, "#a0a6aa", spec=0.7))
    rrect(ctx, 19, -4.2, 13, 8.4, 2.6)
    fill(ctx, cyl(0, -4.2, 0, 4.2, "#a3281f", spec=0.5))
    ctx.restore()
    sx, sy = 46, 18
    ctx.move_to(sx, sy - 8)
    for k in range(1, 8):
        a = -math.pi / 2 + k * math.pi / 4
        r = 8 if k % 2 == 0 else 2.2
        ctx.line_to(sx + math.cos(a) * r, sy + math.sin(a) * r)
    ctx.close_path()
    fill(ctx, "#fff4b0")


def i_nominal(ctx, rnd):
    ctx.set_line_cap(cairo.LINE_CAP_ROUND)
    ctx.set_line_join(cairo.LINE_JOIN_ROUND)
    for w, col in ((9, "#0e3a14"), (6, "#5ad25a")):
        ctx.move_to(18, 33)
        ctx.line_to(28, 43)
        ctx.line_to(46, 21)
        ctx.set_source_rgba(*rgb(col))
        ctx.set_line_width(w)
        ctx.stroke()


ICONS = [i_housing_open, i_moisture, i_corrosion, i_blown_fuse, i_wire_bypass, i_loose_terminal,
         i_capacitor_ripple, i_scorched, i_tape_patch, i_fried_board, i_fine_tuned, i_nominal]


def render_frame(path):
    """The disc and steel ring that go under every icon, like the vanilla status icons."""
    n = CELL * SS
    s = cairo.ImageSurface(cairo.FORMAT_ARGB32, n, n)
    ctx = cairo.Context(s)
    ctx.scale(SS, SS)
    ctx.arc(C, C, 30.5, 0, 2 * math.pi)
    fill(ctx, "#0b0c0d")
    ctx.arc(C, C, 29.3, 0, 2 * math.pi)
    fill(ctx, grad(8, 6, 56, 58, [(0, "#f2f3f2"), (0.35, "#b9bdbf"), (0.6, "#7d8286"), (1, "#3c4043")]))
    ctx.arc(C, C, 26.6, 0, 2 * math.pi)
    fill(ctx, grad(8, 6, 56, 58, [(0, "#3a3e41"), (0.5, "#8b9094"), (1, "#d9dcdd")]))
    ctx.arc(C, C, 25.4, 0, 2 * math.pi)
    g = cairo.RadialGradient(C - 6, C - 9, 2, C, C, 26)
    g.add_color_stop_rgba(0, *rgb("#2e3133"))
    g.add_color_stop_rgba(0.7, *rgb("#121314"))
    g.add_color_stop_rgba(1, *rgb("#050505"))
    fill(ctx, g)
    s.write_to_png(path)


def render_icon(fn, path):
    n = CELL * SS
    s = cairo.ImageSurface(cairo.FORMAT_ARGB32, n, n)
    ctx = cairo.Context(s)
    ctx.scale(SS, SS)
    # keep the art inside the disc's opening
    ctx.arc(C, C, 24.8, 0, 2 * math.pi)
    ctx.clip()
    fn(ctx, random.Random(fn.__name__))
    s.write_to_png(path)


def main():
    tmp = tempfile.mkdtemp(prefix="eeui_")
    cells = []
    for i, fn in enumerate(ICONS):
        raw = os.path.join(tmp, f"i{i}_raw.png")
        render_icon(fn, raw)
        sized = os.path.join(tmp, f"i{i}_sized.png")
        im(raw, "-filter", "Lanczos", "-resize", f"{CELL}x{CELL}", "-unsharp", "0x0.6+0.6+0", sized)
        out = os.path.join(tmp, f"i{i}.png")
        outline(sized, out)
        cells.append(out)
    raw = os.path.join(tmp, "frame_raw.png")
    render_frame(raw)
    out = os.path.join(tmp, "frame.png")
    im(raw, "-filter", "Lanczos", "-resize", f"{CELL}x{CELL}", out)
    cells.append(out)
    icons = os.path.join(UI, "SymptomIcons.png")
    im(*cells, "+append", "-define", "png:color-type=6", "-strip", icons)
    print(f"wrote {os.path.relpath(icons)} ({len(cells)} cells of {CELL} px)")

    parts, y = [], 0
    for name, fn in BOXES:
        probe = cairo.Context(cairo.ImageSurface(cairo.FORMAT_ARGB32, 1, 1))
        info = fn(probe, random.Random(0))
        w, h = info["size"]
        s = cairo.ImageSurface(cairo.FORMAT_ARGB32, w * SS, h * SS)
        ctx = cairo.Context(s)
        ctx.scale(SS, SS)
        fn(ctx, random.Random(name))
        raw = os.path.join(tmp, name + "_raw.png")
        s.write_to_png(raw)
        sized = os.path.join(tmp, name + "_sized.png")
        im(raw, "-filter", "Lanczos", "-resize", f"{w}x{h}!", "-unsharp", "0x0.5+0.4+0", sized)
        out = os.path.join(tmp, name + ".png")
        outline(sized, out)
        parts.append((name, out, w, h, info, y))
        y += h + 2
    # A soft LED glow, white so the client can tint it: the status lamp inside the open boxes, and the green or red
    # LED on the front of a closed Power Distributor.
    n = 16
    s = cairo.ImageSurface(cairo.FORMAT_ARGB32, n * SS, n * SS)
    ctx = cairo.Context(s)
    ctx.scale(SS, SS)
    g = cairo.RadialGradient(n / 2, n / 2, 0, n / 2, n / 2, n / 2)
    g.add_color_stop_rgba(0, 1, 1, 1, 1)
    g.add_color_stop_rgba(0.22, 1, 1, 1, 0.95)
    g.add_color_stop_rgba(0.45, 1, 1, 1, 0.35)
    g.add_color_stop_rgba(1, 1, 1, 1, 0)
    ctx.set_source(g)
    ctx.paint()
    raw = os.path.join(tmp, "led_raw.png")
    s.write_to_png(raw)
    led = os.path.join(tmp, "led.png")
    im(raw, "-filter", "Lanczos", "-resize", f"{n}x{n}", led)
    led_y = y
    y += n + 2
    sheet_w = max(p[2] for p in parts)
    args = ["-size", f"{sheet_w}x{y - 2}", "xc:none", led, "-geometry", f"+0+{led_y}", "-composite"]
    for name, path, w, h, info, py in parts:
        args += [path, "-geometry", f"+0+{py}", "-composite"]
    housing = os.path.join(UI, "OpenHousing.png")
    im(*args, "-define", "png:color-type=6", "-strip", housing)
    print(f"wrote {os.path.relpath(housing)}")
    for name, path, w, h, info, py in parts:
        print(f"  {name:16s} sourcerect 0,{py},{w},{h}  origin {info['origin']}  lamp {info['lamp']}")
    print(f"  {'led':16s} sourcerect 0,{led_y},{n},{n}")


if __name__ == "__main__":
    main()

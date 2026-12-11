#!/usr/bin/env python3
"""Draws EngineerExpanded's item sheet (Content/Items/EngineerItems.png).

Every item is drawn once as vector art with pycairo, at many times its final size, and rendered twice:
  - an inventory icon, 128x128, long tools turned diagonally the way vanilla icons are;
  - a world sprite, horizontal and cropped tight, at vanilla pixel density for an item of scale 0.5.
ImageMagick downsamples both and adds the thin dark outline vanilla sprites have.

Needs python3-cairo and ImageMagick's `convert`. Run from anywhere:
    python3 mods/EngineerExpanded/art/make_item_sprites.py
It prints the source rects to put into EngineerItems.xml.
"""
import math
import os
import random
import subprocess
import tempfile
import zlib

import cairo

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "ContentPackageBuilder", "Content", "Items", "EngineerItems.png")

ICON = 128          # inventory icon cell
ICON_FIT = 106      # the icon's longest side inside its cell
WORLD_SS = 8        # supersampling of world sprites
ICON_UNIT = 16      # pixels per design unit when rendering an icon before it is scaled to fit
OUTLINE = "#16130f"

# ---------------------------------------------------------------- helpers


def rgb(h, a=1.0):
    h = h.lstrip("#")
    return (int(h[0:2], 16) / 255, int(h[2:4], 16) / 255, int(h[4:6], 16) / 255, a)


def shade(c, f):
    """Lighten (f > 0) or darken (f < 0) a hex colour."""
    r, g, b, _ = rgb(c)
    if f >= 0:
        r, g, b = r + (1 - r) * f, g + (1 - g) * f, b + (1 - b) * f
    else:
        r, g, b = r * (1 + f), g * (1 + f), b * (1 + f)
    return "#%02x%02x%02x" % (round(r * 255), round(g * 255), round(b * 255))


def grad(x0, y0, x1, y1, stops):
    g = cairo.LinearGradient(x0, y0, x1, y1)
    for off, col in stops:
        g.add_color_stop_rgba(off, *(rgb(col) if isinstance(col, str) else col))
    return g


def cyl(x0, y0, x1, y1, base, spec=0.55, dark=-0.55):
    """Shading across a cylinder lit from above: dark rim, highlight band, core, shadowed bottom."""
    return grad(x0, y0, x1, y1, [
        (0.00, shade(base, dark * 0.6)),
        (0.12, shade(base, 0.15)),
        (0.26, shade(base, spec)),
        (0.38, shade(base, 0.1)),
        (0.70, base),
        (0.90, shade(base, dark * 0.75)),
        (1.00, shade(base, dark)),
    ])


def rrect(ctx, x, y, w, h, r):
    r = min(r, w / 2, h / 2)
    ctx.new_sub_path()
    ctx.arc(x + w - r, y + r, r, -math.pi / 2, 0)
    ctx.arc(x + w - r, y + h - r, r, 0, math.pi / 2)
    ctx.arc(x + r, y + h - r, r, math.pi / 2, math.pi)
    ctx.arc(x + r, y + r, r, math.pi, 3 * math.pi / 2)
    ctx.close_path()


def fill(ctx, src):
    if isinstance(src, str):
        ctx.set_source_rgba(*rgb(src))
    elif isinstance(src, tuple):
        ctx.set_source_rgba(*src)
    else:
        ctx.set_source(src)
    ctx.fill_preserve()
    ctx.new_path()


def line(ctx, pts, col, w, a=1.0, cap=cairo.LINE_CAP_ROUND):
    ctx.move_to(*pts[0])
    for p in pts[1:]:
        ctx.line_to(*p)
    ctx.set_source_rgba(*rgb(col, a))
    ctx.set_line_width(w)
    ctx.set_line_cap(cap)
    ctx.stroke()


def grime(ctx, rnd, x, y, w, h, n, cols, size=(0.2, 0.9), alpha=(0.05, 0.25)):
    """Speckles and smudges, clipped by whatever clip the caller set: dirt, wear and pitting."""
    for _ in range(n):
        cx, cy = x + rnd.random() * w, y + rnd.random() * h
        r = rnd.uniform(*size)
        ctx.save()
        ctx.translate(cx, cy)
        ctx.scale(1, rnd.uniform(0.4, 1))
        ctx.rotate(rnd.random() * math.pi)
        ctx.arc(0, 0, r, 0, 2 * math.pi)
        ctx.restore()
        ctx.set_source_rgba(*rgb(rnd.choice(cols), rnd.uniform(*alpha)))
        ctx.fill()


def scratches(ctx, rnd, x, y, w, h, n, col="#ffffff", alpha=(0.1, 0.35), length=(0.6, 2.5), width=0.12):
    for _ in range(n):
        cx, cy = x + rnd.random() * w, y + rnd.random() * h
        ang = rnd.uniform(-0.5, 0.5) + (math.pi if rnd.random() < 0.5 else 0)
        ln = rnd.uniform(*length)
        line(ctx, [(cx, cy), (cx + math.cos(ang) * ln, cy + math.sin(ang) * ln)], col, width, rnd.uniform(*alpha))


def edge_light(ctx, x0, y0, x1, y1, a=0.45, w=0.35):
    line(ctx, [(x0, y0), (x1, y1)], "#ffffff", w, a)


# ---------------------------------------------------------------- items
# Each draw function works in design units, one unit being one world pixel at item scale 0.5, light from the
# top left. `icon` is True when the drawing becomes the inventory icon, which may show a little more.


def vde_screwdriver(ctx, rnd, icon):
    # Insulated (VDE) screwdriver: two-tone moulded grip, insulation sleeve up to a short bare blade.
    W, H = 72, 16
    cy = H / 2
    red, yellow = "#a3281f", "#c99a2a"
    # grip: bulbous back, waist, flared front guard
    ctx.move_to(2, cy - 5.2)
    ctx.curve_to(6, cy - 7.6, 14, cy - 7.4, 20, cy - 6.4)
    ctx.curve_to(24, cy - 5.8, 27, cy - 6.4, 30, cy - 7.0)
    ctx.line_to(32.5, cy - 7.0)
    ctx.line_to(33.5, cy - 3.6)
    ctx.line_to(33.5, cy + 3.6)
    ctx.line_to(32.5, cy + 7.0)
    ctx.line_to(30, cy + 7.0)
    ctx.curve_to(27, cy + 6.4, 24, cy + 5.8, 20, cy + 6.4)
    ctx.curve_to(14, cy + 7.4, 6, cy + 7.6, 2, cy + 5.2)
    ctx.curve_to(0.2, cy + 3.5, 0.2, cy - 3.5, 2, cy - 5.2)
    ctx.close_path()
    grip = ctx.copy_path()
    fill(ctx, cyl(0, cy - 7.6, 0, cy + 7.6, red))
    ctx.save()
    ctx.append_path(grip)
    ctx.clip()
    # yellow overmould: back cap and soft side panels
    ctx.rectangle(0, 0, 5.5, H)
    fill(ctx, cyl(0, cy - 7.6, 0, cy + 7.6, yellow))
    rrect(ctx, 8, cy - 2.6, 17, 5.2, 2.6)
    fill(ctx, cyl(0, cy - 2.6, 0, cy + 2.6, yellow, spec=0.45))
    # grooves in the panel
    for gx in range(10, 25, 3):
        line(ctx, [(gx, cy - 2.0), (gx, cy + 2.0)], shade(yellow, -0.6), 0.55, 0.7)
        line(ctx, [(gx + 0.6, cy - 2.0), (gx + 0.6, cy + 2.0)], shade(yellow, 0.5), 0.3, 0.5)
    grime(ctx, rnd, 0, 0, 34, H, 90, ["#2a1d14", "#000000"], alpha=(0.04, 0.16))
    scratches(ctx, rnd, 2, cy - 6, 30, 4, 8, alpha=(0.08, 0.22))
    ctx.restore()
    # tiny 1000V mark: a white double triangle on the front guard
    ctx.move_to(29.2, cy - 1.6)
    ctx.line_to(31.3, cy)
    ctx.line_to(29.2, cy + 1.6)
    ctx.close_path()
    fill(ctx, "#ece6d6")
    # insulation sleeve on the shaft
    rrect(ctx, 33.5, cy - 2.3, 31, 4.6, 1.2)
    fill(ctx, cyl(0, cy - 2.3, 0, cy + 2.3, red, spec=0.5))
    line(ctx, [(34, cy - 1.7), (63.5, cy - 1.7)], "#ffffff", 0.35, 0.35)
    # bare flat blade
    ctx.move_to(64.5, cy - 1.7)
    ctx.line_to(70, cy - 1.1)
    ctx.line_to(71.6, cy - 0.9)
    ctx.line_to(71.6, cy + 0.9)
    ctx.line_to(70, cy + 1.1)
    ctx.line_to(64.5, cy + 1.7)
    ctx.close_path()
    fill(ctx, cyl(0, cy - 1.7, 0, cy + 1.7, "#8d9399", spec=0.7))
    line(ctx, [(65, cy - 0.9), (71, cy - 0.5)], "#ffffff", 0.3, 0.55)
    return W, H


def multimeter(ctx, rnd, icon):
    # Handheld multimeter in a rubber holster: display, range dial, probe jacks.
    W, H = 34, 50
    holster = "#b07a24"
    rrect(ctx, 0.5, 0.5, 33, 49, 5)
    fill(ctx, grad(0, 0, 34, 50, [(0, shade(holster, 0.25)), (0.5, holster), (1, shade(holster, -0.45))]))
    ctx.save()
    rrect(ctx, 0.5, 0.5, 33, 49, 5)
    ctx.clip()
    grime(ctx, rnd, 0, 0, W, H, 160, ["#3b2508", "#000000", "#5a4a30"], alpha=(0.04, 0.18))
    scratches(ctx, rnd, 0, 0, W, H, 14, alpha=(0.06, 0.18))
    ctx.restore()
    edge_light(ctx, 5, 1.0, 29, 1.0, 0.4, 0.4)
    # grip bumps on the holster's sides
    for yy in (14, 22, 30, 38):
        rrect(ctx, 0.9, yy, 1.6, 4.5, 0.8)
        fill(ctx, shade(holster, -0.35))
        rrect(ctx, 31.5, yy, 1.6, 4.5, 0.8)
        fill(ctx, shade(holster, -0.35))
    # body face
    rrect(ctx, 3.2, 3.2, 27.6, 43.6, 3)
    fill(ctx, grad(0, 3, 0, 47, [(0, "#4a4d50"), (0.5, "#36393c"), (1, "#25272a")]))
    edge_light(ctx, 5.5, 3.6, 28.5, 3.6, 0.25, 0.3)
    # LCD
    rrect(ctx, 6, 6, 22, 11, 1.2)
    fill(ctx, "#1b1d1e")
    rrect(ctx, 7, 7, 20, 9, 0.8)
    fill(ctx, grad(7, 7, 27, 16, [(0, "#a9b98c"), (0.6, "#8fa274"), (1, "#73865c")]))
    # digits "230" as seven-segment bars
    seg = {"2": "abged", "3": "abgcd", "0": "abcdef"}
    for i, ch in enumerate("230"):
        x0, y0, sw, sh = 11.6 + i * 5.0, 8.4, 3.2, 6.2
        pts = {
            "a": [(x0, y0), (x0 + sw, y0)], "g": [(x0, y0 + sh / 2), (x0 + sw, y0 + sh / 2)],
            "d": [(x0, y0 + sh), (x0 + sw, y0 + sh)], "b": [(x0 + sw, y0), (x0 + sw, y0 + sh / 2)],
            "c": [(x0 + sw, y0 + sh / 2), (x0 + sw, y0 + sh)], "f": [(x0, y0), (x0, y0 + sh / 2)],
            "e": [(x0, y0 + sh / 2), (x0, y0 + sh)],
        }
        for s in seg[ch]:
            line(ctx, pts[s], "#26301c", 0.8, 0.9, cairo.LINE_CAP_SQUARE)
    ctx.move_to(7, 7)
    ctx.line_to(17, 7)
    ctx.line_to(12, 16)
    ctx.line_to(7, 16)
    ctx.close_path()
    ctx.set_source_rgba(1, 1, 1, 0.12)
    ctx.fill()
    # range marks around the dial
    dx, dy = 17, 29
    for k in range(11):
        a = math.radians(200 + k * 14)
        line(ctx, [(dx + math.cos(a) * 7.6, dy + math.sin(a) * 7.6), (dx + math.cos(a) * 8.8, dy + math.sin(a) * 8.8)],
             "#d8d4c8" if k % 5 else "#e0b030", 0.45, 0.8)
    # dial
    ctx.arc(dx, dy, 6.6, 0, 2 * math.pi)
    fill(ctx, "#121314")
    ctx.arc(dx, dy, 5.8, 0, 2 * math.pi)
    g = cairo.RadialGradient(dx - 2, dy - 2.5, 0.3, dx, dy, 6)
    g.add_color_stop_rgba(0, *rgb("#6d7276"))
    g.add_color_stop_rgba(1, *rgb("#202224"))
    fill(ctx, g)
    rrect(ctx, dx - 1.3, dy - 5.6, 2.6, 11.2, 1.0)
    fill(ctx, grad(dx - 1.3, 0, dx + 1.3, 0, [(0, "#5a5e62"), (0.4, "#9aa0a5"), (1, "#3a3d40")]))
    line(ctx, [(dx, dy - 5.0), (dx, dy - 3.0)], "#e8e2d0", 0.5)
    # probe jacks
    for jx, col in ((9, "#1c1c1c"), (17, "#1c1c1c"), (25, "#a8241c")):
        ctx.arc(jx, 41.5, 2.2, 0, 2 * math.pi)
        fill(ctx, "#0d0d0d")
        ctx.arc(jx, 41.5, 1.7, 0, 2 * math.pi)
        fill(ctx, col if col != "#1c1c1c" else "#2c2c2c")
        ctx.arc(jx, 41.5, 0.7, 0, 2 * math.pi)
        fill(ctx, "#050505")
    if icon:
        # leads coming out of the jacks
        for jx, col, end in ((9, "#26282a", (-3, 60)), (25, "#b02a20", (40, 58))):
            ctx.move_to(jx, 41.5)
            ctx.curve_to(jx, 50, end[0] * 0.6 + jx * 0.4, end[1] - 2, *end)
            ctx.set_source_rgba(*rgb(shade(col, -0.5)))
            ctx.set_line_width(2.2)
            ctx.stroke()
            ctx.move_to(jx, 41.5)
            ctx.curve_to(jx, 50, end[0] * 0.6 + jx * 0.4, end[1] - 2, *end)
            ctx.set_source_rgba(*rgb(col))
            ctx.set_line_width(1.4)
            ctx.stroke()
    return W, H


def soldering_iron(ctx, rnd, icon):
    # Soldering iron: ribbed rubber grip, heat guard, steel barrel blued by heat, tinned copper tip.
    W, H = 80, 16
    cy = H / 2
    grip = "#3a4654"
    # cable leaving the back
    if icon:
        ctx.move_to(4, cy)
        ctx.curve_to(-6, cy + 2, -8, cy + 14, 4, cy + 20)
        ctx.set_source_rgba(*rgb("#141414"))
        ctx.set_line_width(2.4)
        ctx.stroke()
        ctx.move_to(4, cy)
        ctx.curve_to(-6, cy + 2, -8, cy + 14, 4, cy + 20)
        ctx.set_source_rgba(*rgb("#303234"))
        ctx.set_line_width(1.6)
        ctx.stroke()
    # strain relief
    ctx.move_to(0.5, cy - 2.0)
    ctx.line_to(6, cy - 3.2)
    ctx.line_to(6, cy + 3.2)
    ctx.line_to(0.5, cy + 2.0)
    ctx.close_path()
    fill(ctx, cyl(0, cy - 3.2, 0, cy + 3.2, "#26282a"))
    for xx in (2, 3.6):
        line(ctx, [(xx, cy - 2.3), (xx, cy + 2.3)], "#0a0a0a", 0.4, 0.8)
    # grip
    ctx.move_to(6, cy - 4.4)
    ctx.curve_to(14, cy - 5.6, 24, cy - 5.6, 32, cy - 4.6)
    ctx.line_to(32, cy + 4.6)
    ctx.curve_to(24, cy + 5.6, 14, cy + 5.6, 6, cy + 4.4)
    ctx.close_path()
    gp = ctx.copy_path()
    fill(ctx, cyl(0, cy - 5.6, 0, cy + 5.6, grip))
    ctx.save()
    ctx.append_path(gp)
    ctx.clip()
    for gx in range(9, 31, 2):
        line(ctx, [(gx, cy - 6), (gx, cy + 6)], shade(grip, -0.65), 0.5, 0.75)
        line(ctx, [(gx + 0.55, cy - 6), (gx + 0.55, cy + 6)], shade(grip, 0.45), 0.25, 0.4)
    grime(ctx, rnd, 6, 0, 26, H, 70, ["#000000", "#8a7a60"], alpha=(0.04, 0.15))
    ctx.restore()
    # heat guard collar
    rrect(ctx, 31.5, cy - 5.4, 6, 10.8, 1.2)
    fill(ctx, cyl(0, cy - 5.4, 0, cy + 5.4, "#7d8288", spec=0.65))
    line(ctx, [(34.5, cy - 5.2), (34.5, cy + 5.2)], "#2c2e30", 0.35, 0.7)
    # barrel with heat tint towards the tip
    rrect(ctx, 37.5, cy - 1.9, 33, 3.8, 0.6)
    fill(ctx, grad(37.5, 0, 70.5, 0, [(0, "#9aa0a6"), (0.55, "#8d8f8a"), (0.75, "#8a7356"), (0.9, "#5e5a80"), (1, "#4e5266")]))
    ctx.save()
    rrect(ctx, 37.5, cy - 1.9, 33, 3.8, 0.6)
    ctx.clip()
    ctx.rectangle(37, cy - 2, 34, 4)
    fill(ctx, grad(0, cy - 1.9, 0, cy + 1.9, [(0, (0, 0, 0, 0.35)), (0.25, (1, 1, 1, 0.45)), (0.45, (1, 1, 1, 0.05)),
                                                 (0.85, (0, 0, 0, 0.3)), (1, (0, 0, 0, 0.55))]))
    ctx.restore()
    # vent slots in the barrel near the collar
    for vx in (40, 43, 46):
        rrect(ctx, vx, cy - 1.0, 1.6, 2.0, 0.4)
        fill(ctx, "#1c1d1e")
    # tip
    ctx.move_to(70.5, cy - 1.6)
    ctx.line_to(77.5, cy - 0.6)
    ctx.curve_to(79.6, cy - 0.4, 79.6, cy + 0.4, 77.5, cy + 0.6)
    ctx.line_to(70.5, cy + 1.6)
    ctx.close_path()
    fill(ctx, cyl(0, cy - 1.6, 0, cy + 1.6, "#a5623a", spec=0.6))
    ctx.move_to(75.5, cy - 0.9)
    ctx.line_to(77.5, cy - 0.6)
    ctx.curve_to(79.6, cy - 0.4, 79.6, cy + 0.4, 77.5, cy + 0.6)
    ctx.line_to(75.5, cy + 0.9)
    ctx.close_path()
    fill(ctx, cyl(0, cy - 0.9, 0, cy + 0.9, "#c4c8cc", spec=0.8))
    return W, H


def steel_wool(ctx, rnd, icon):
    # A pad of steel wool: a dark lumpy core under a mass of fine bright fibres.
    W, H = 36, 24
    cx, cy = W / 2, H / 2
    pts = []
    for k in range(18):
        a = k / 18 * 2 * math.pi
        r = 1 + rnd.uniform(-0.09, 0.07)
        pts.append((cx + math.cos(a) * 15.5 * r, cy + math.sin(a) * 9.0 * r))
    ctx.move_to(*pts[0])
    for k in range(1, len(pts) + 1):
        p0, p1 = pts[k - 1], pts[k % len(pts)]
        ctx.curve_to(p0[0] + (p1[0] - p0[0]) * 0.3, p0[1] + (p1[1] - p0[1]) * 0.3 + 0.4,
                     p0[0] + (p1[0] - p0[0]) * 0.7, p0[1] + (p1[1] - p0[1]) * 0.7 - 0.4, *p1)
    ctx.close_path()
    blob = ctx.copy_path()
    g = cairo.RadialGradient(cx - 5, cy - 4, 1, cx, cy + 2, 17)
    g.add_color_stop_rgba(0, *rgb("#8c9196"))
    g.add_color_stop_rgba(0.6, *rgb("#5b6066"))
    g.add_color_stop_rgba(1, *rgb("#2e3135"))
    fill(ctx, g)
    ctx.save()
    ctx.append_path(blob)
    ctx.clip()
    # clumps: the pad is a tangle of balled-up wool, each ball lit from the top left
    for _ in range(9):
        bx, by = rnd.uniform(5, W - 5), rnd.uniform(5, H - 4)
        br = rnd.uniform(4.5, 7.5)
        g = cairo.RadialGradient(bx - br * 0.35, by - br * 0.4, 0.3, bx, by, br)
        g.add_color_stop_rgba(0, *rgb("#b4babf", 0.55))
        g.add_color_stop_rgba(0.6, *rgb("#5d6369", 0.25))
        g.add_color_stop_rgba(1, *rgb("#1a1c1e", 0.0))
        ctx.arc(bx, by, br, 0, 2 * math.pi)
        ctx.set_source(g)
        ctx.fill()
    # shadowed underside
    ctx.rectangle(0, 0, W, H)
    ctx.set_source(grad(0, 0, 0, H, [(0, (0, 0, 0, 0)), (0.55, (0, 0, 0, 0.05)), (1, (0, 0, 0, 0.55))]))
    ctx.fill()
    for _ in range(900):
        x, y = rnd.uniform(0, W), rnd.uniform(0, H)
        ang = rnd.uniform(0, 2 * math.pi)
        ln = rnd.uniform(1.5, 5)
        bend = rnd.uniform(-1.6, 1.6)
        top = 1 - (y / H)  # brighter fibres towards the light
        light = rnd.random() < 0.15 + 0.6 * top * top
        col = rnd.choice(["#d9dde0", "#b8bec4", "#eef0f2"]) if light else rnd.choice(["#1c1e20", "#3c4044", "#4c5258"])
        ctx.move_to(x, y)
        ctx.curve_to(x + math.cos(ang) * ln * 0.3 - math.sin(ang) * bend, y + math.sin(ang) * ln * 0.3 + math.cos(ang) * bend,
                     x + math.cos(ang) * ln * 0.7 - math.sin(ang) * bend, y + math.sin(ang) * ln * 0.7 + math.cos(ang) * bend,
                     x + math.cos(ang) * ln, y + math.sin(ang) * ln)
        ctx.set_source_rgba(*rgb(col, rnd.uniform(0.35, 0.85)))
        ctx.set_line_width(rnd.uniform(0.12, 0.3))
        ctx.stroke()
    # a few rust spots: the pad has been used on wet contacts
    grime(ctx, rnd, 4, 8, 28, 14, 14, ["#7a4420", "#9a5a28"], size=(0.4, 1.3), alpha=(0.15, 0.35))
    ctx.restore()
    return W, H


def drying_spray(ctx, rnd, icon):
    # Can of compressed air / contact dryer with a red extension straw.
    W, H = 24, 54
    can = "#2f6f7a"
    # domed top
    ctx.move_to(3, 13)
    ctx.curve_to(3, 9.5, 7, 7.8, 12, 7.8)
    ctx.curve_to(17, 7.8, 21, 9.5, 21, 13)
    ctx.close_path()
    fill(ctx, cyl(3, 0, 21, 0, "#9aa1a7", spec=0.7))
    # nozzle cap
    rrect(ctx, 8.6, 3.2, 6.8, 5.6, 1.0)
    fill(ctx, cyl(8.6, 0, 15.4, 0, "#ecebe6", spec=0.5, dark=-0.4))
    rrect(ctx, 14.6, 4.4, 3.0, 1.8, 0.5)
    fill(ctx, "#d8d7d0")
    # red straw from the nozzle: level in the world sprite, raised in the icon
    line(ctx, [(17.4, 5.3), (23.4, 5.3)] if not icon else [(17.4, 5.3), (19.5, 4.5), (23.5, 0.6)], "#8c1610", 1.1)
    line(ctx, [(17.4, 5.0), (23.2, 5.0)] if not icon else [(17.4, 5.0), (19.4, 4.2), (23.2, 0.4)], "#d23a2a", 0.45)
    # can body
    rrect(ctx, 2.5, 12.5, 19, 39.5, 1.2)
    fill(ctx, cyl(2.5, 0, 21.5, 0, can, spec=0.5))
    # rims
    for yy in (12.2, 50.2):
        rrect(ctx, 2.2, yy, 19.6, 2.2, 0.8)
        fill(ctx, cyl(2.2, 0, 21.8, 0, "#a7adb3", spec=0.75))
    ctx.save()
    rrect(ctx, 2.5, 14.2, 19, 36, 0.5)
    ctx.clip()
    # label band
    ctx.rectangle(2, 22, 21, 16)
    fill(ctx, cyl(2.5, 0, 21.5, 0, "#e4e0d2", spec=0.35, dark=-0.45))
    ctx.rectangle(2, 22, 21, 1.0)
    fill(ctx, cyl(2.5, 0, 21.5, 0, "#c8a020", spec=0.4))
    ctx.rectangle(2, 37, 21, 1.0)
    fill(ctx, cyl(2.5, 0, 21.5, 0, "#c8a020", spec=0.4))
    # water drop crossed out by a gust: what the can is for
    ctx.move_to(10.5, 25.0)
    ctx.curve_to(12.6, 28.2, 13.8, 29.6, 13.8, 31.2)
    ctx.curve_to(13.8, 33.2, 12.3, 34.4, 10.5, 34.4)
    ctx.curve_to(8.7, 34.4, 7.2, 33.2, 7.2, 31.2)
    ctx.curve_to(7.2, 29.6, 8.4, 28.2, 10.5, 25.0)
    ctx.close_path()
    fill(ctx, can)
    for k, yy in enumerate((27.0, 30.0, 33.0)):
        ctx.move_to(13.2, yy)
        ctx.curve_to(15.5, yy - 1.0, 17.5, yy + 1.0, 19.5 - k * 0.6, yy)
        ctx.set_source_rgba(*rgb("#3a3a36"))
        ctx.set_line_width(0.6)
        ctx.stroke()
    grime(ctx, rnd, 2, 12, 20, 40, 120, ["#000000", "#3a2c1a", "#5a5040"], alpha=(0.04, 0.16))
    scratches(ctx, rnd, 2, 14, 20, 36, 16, alpha=(0.1, 0.3), length=(0.5, 1.8))
    ctx.restore()
    return W, H


def fuse(ctx, rnd, icon):
    # Glass cartridge fuse: brass end caps, glass tube with the fuse wire inside.
    W, H = 44, 16
    cy = H / 2
    brass = "#a8873e"
    # glass tube
    rrect(ctx, 8, cy - 5.6, 28, 11.2, 1)
    fill(ctx, (0.80, 0.90, 0.92, 0.55))
    # wire, with the thin neck that melts
    ctx.move_to(8, cy + 0.6)
    ctx.curve_to(16, cy + 0.6, 19, cy - 0.6, 22, cy)
    ctx.curve_to(25, cy + 0.6, 28, cy - 0.6, 36, cy - 0.6)
    ctx.set_source_rgba(*rgb("#6b6258"))
    ctx.set_line_width(0.8)
    ctx.stroke()
    ctx.arc(22, cy, 0.8, 0, 2 * math.pi)
    fill(ctx, "#8a7f70")
    # glass shading and reflections
    rrect(ctx, 8, cy - 5.6, 28, 11.2, 1)
    fill(ctx, grad(0, cy - 5.6, 0, cy + 5.6, [(0, (0.25, 0.35, 0.38, 0.55)), (0.18, (1, 1, 1, 0.55)), (0.3, (1, 1, 1, 0.08)),
                                               (0.75, (1, 1, 1, 0.0)), (0.88, (1, 1, 1, 0.25)), (1, (0.2, 0.3, 0.32, 0.6))]))
    line(ctx, [(10, cy - 3.8), (34, cy - 3.8)], "#ffffff", 0.5, 0.65)
    # end caps
    for x0 in (0.8, 35):
        rrect(ctx, x0, cy - 6.8, 8.2, 13.6, 1.4)
        fill(ctx, cyl(0, cy - 6.8, 0, cy + 6.8, brass, spec=0.7))
        ctx.save()
        rrect(ctx, x0, cy - 6.8, 8.2, 13.6, 1.4)
        ctx.clip()
        grime(ctx, rnd, x0, cy - 7, 8.2, 14, 40, ["#3a2a10", "#5a7a50", "#000000"], alpha=(0.06, 0.2))
        ctx.restore()
        # rolled rim where the cap meets the glass
        rx = x0 + 7.4 if x0 < 10 else x0 + 0.1
        rrect(ctx, rx, cy - 6.6, 0.7, 13.2, 0.3)
        fill(ctx, shade(brass, -0.5))
    # rating stamp on a cap
    line(ctx, [(37.6, cy - 1.2), (41.6, cy - 1.2)], "#3a2a10", 0.45, 0.6)
    line(ctx, [(37.6, cy + 0.4), (40.6, cy + 0.4)], "#3a2a10", 0.45, 0.6)
    return W, H


def capacitor(ctx, rnd, icon):
    # Electrolytic capacitor: aluminium can in a printed sleeve, scored vent on top, two leads.
    W, H = 20, 38
    sleeve = "#26365e"
    # leads
    line(ctx, [(6.6, 26), (6.6, 37.4)], "#6e7378", 0.9, 1, cairo.LINE_CAP_BUTT)
    line(ctx, [(13.4, 26), (13.4, 35.2)], "#6e7378", 0.9, 1, cairo.LINE_CAP_BUTT)
    line(ctx, [(6.4, 26), (6.4, 37.4)], "#c9ced2", 0.3, 0.8, cairo.LINE_CAP_BUTT)
    line(ctx, [(13.2, 26), (13.2, 35.2)], "#c9ced2", 0.3, 0.8, cairo.LINE_CAP_BUTT)
    # rubber bung
    rrect(ctx, 2.6, 24.0, 14.8, 3.2, 0.8)
    fill(ctx, cyl(2.6, 0, 17.4, 0, "#2a2a2a", spec=0.3))
    # can in sleeve
    rrect(ctx, 1.2, 3.0, 17.6, 22.4, 1.6)
    fill(ctx, cyl(1.2, 0, 18.8, 0, sleeve, spec=0.45))
    ctx.save()
    rrect(ctx, 1.2, 3.0, 17.6, 22.4, 1.6)
    ctx.clip()
    # crimp groove near the bottom
    ctx.rectangle(0, 20.6, 20, 1.0)
    fill(ctx, grad(1.2, 0, 18.8, 0, [(0, "#0a0f20"), (0.3, "#3c4c80"), (1, "#0a0f20")]))
    # polarity stripe with minus signs
    ctx.rectangle(12.4, 0, 4.2, 30)
    fill(ctx, grad(12.4, 0, 16.6, 0, [(0, "#8b93a8"), (0.5, "#c4cad8"), (1, "#7b8398")]))
    for yy in (7, 12, 17):
        line(ctx, [(13.6, yy), (15.4, yy)], sleeve, 0.7, 1, cairo.LINE_CAP_BUTT)
    # value print
    for k, yy in enumerate((9, 12.5, 16)):
        line(ctx, [(4.2, yy), (9.6 - k * 1.2, yy)], "#d0d4de", 0.5, 0.55, cairo.LINE_CAP_BUTT)
    grime(ctx, rnd, 1, 3, 18, 23, 60, ["#000000", "#6a5a40"], alpha=(0.04, 0.15))
    ctx.restore()
    # aluminium top, seen a little from above
    ctx.save()
    ctx.translate(10, 3.4)
    ctx.scale(8.4, 2.2)
    ctx.arc(0, 0, 1, 0, 2 * math.pi)
    ctx.restore()
    fill(ctx, grad(1.6, 0, 18.4, 0, [(0, "#8d949a"), (0.35, "#e4e8ea"), (1, "#7d848a")]))
    line(ctx, [(7.2, 3.4), (12.8, 3.4)], "#5a6066", 0.35, 0.9)
    line(ctx, [(10, 2.0), (10, 4.8)], "#5a6066", 0.35, 0.9)
    return W, H


def electrical_tape(ctx, rnd, icon):
    # Roll of black insulating tape, seen from the side so the wound layers show, with a loose end.
    W, H = 36, 36
    cx, cy = 17, 17.5
    # loose end hanging down from the roll
    ctx.move_to(cx + 14.6, cy + 1)
    ctx.curve_to(cx + 16.5, cy + 8, cx + 16.5, cy + 13, cx + 15, cy + 17.5)
    ctx.line_to(cx + 10.2, cy + 17.0)
    ctx.curve_to(cx + 12, cy + 12, cx + 12.4, cy + 7, cx + 11.0, cy + 2)
    ctx.close_path()
    fill(ctx, grad(cx + 10, 0, cx + 16.5, 0, [(0, "#0e0e0f"), (0.6, "#2d2f32"), (1, "#151516")]))
    # outer face of the roll
    ctx.arc(cx, cy, 15, 0, 2 * math.pi)
    g = cairo.RadialGradient(cx - 5, cy - 6, 1, cx, cy, 15.5)
    g.add_color_stop_rgba(0, *rgb("#3d4044"))
    g.add_color_stop_rgba(0.55, *rgb("#202224"))
    g.add_color_stop_rgba(1, *rgb("#0b0b0c"))
    fill(ctx, g)
    # wound layers
    ctx.save()
    ctx.arc(cx, cy, 15, 0, 2 * math.pi)
    ctx.clip()
    r = 8.4
    while r < 14.8:
        ctx.arc(cx, cy, r, 0, 2 * math.pi)
        ctx.set_source_rgba(1, 1, 1, rnd.uniform(0.03, 0.08))
        ctx.set_line_width(0.22)
        ctx.stroke()
        r += rnd.uniform(0.45, 0.8)
    # glossy sheen on the side of the roll
    for width, a in ((5.0, 0.05), (3.2, 0.07), (1.6, 0.1)):
        ctx.new_path()
        ctx.arc(cx, cy, 12.2, math.radians(200), math.radians(258))
        ctx.set_source_rgba(1, 1, 1, a)
        ctx.set_line_width(width)
        ctx.set_line_cap(cairo.LINE_CAP_ROUND)
        ctx.stroke()
    grime(ctx, rnd, 2, 2, 30, 30, 60, ["#8a8070", "#ffffff"], alpha=(0.02, 0.08))
    ctx.restore()
    # cardboard core
    ctx.arc(cx, cy, 8.4, 0, 2 * math.pi)
    fill(ctx, cyl(cx - 8.4, cy - 8.4, cx + 8.4, cy + 8.4, "#a8875a", spec=0.3))
    # hole: see-through, with the inside of the core shaded
    ctx.arc(cx, cy, 6.6, 0, 2 * math.pi)
    ctx.set_operator(cairo.OPERATOR_CLEAR)
    ctx.fill()
    ctx.set_operator(cairo.OPERATOR_OVER)
    ctx.arc(cx, cy, 6.6, math.radians(180), math.radians(360))
    ctx.arc_negative(cx, cy + 1.4, 6.3, math.radians(360), math.radians(180))
    ctx.close_path()
    fill(ctx, "#5a4428")
    ctx.arc(cx, cy, 8.4, 0, 2 * math.pi)
    ctx.set_source_rgba(0, 0, 0, 0.6)
    ctx.set_line_width(0.4)
    ctx.stroke()
    ctx.arc(cx, cy, 6.6, 0, 2 * math.pi)
    ctx.set_source_rgba(0, 0, 0, 0.6)
    ctx.set_line_width(0.4)
    ctx.stroke()
    return W, H


# identifier, draw function, icon rotation in degrees (negative turns the right end up)
ITEMS = [
    ("vdescrewdriver", vde_screwdriver, -42),
    ("multimeter", multimeter, 0),
    ("solderingiron", soldering_iron, -42),
    ("steelwool", steel_wool, 0),
    ("dryingspray", drying_spray, 0),
    ("fuse", fuse, -35),
    ("capacitor", capacitor, 0),
    ("electricaltape", electrical_tape, 0),
]

# ---------------------------------------------------------------- rendering


def weather(ctx, rnd, w, h):
    """The same light, dirt and wear over every item, drawn only where the item already is."""
    ctx.save()
    ctx.set_operator(cairo.OPERATOR_ATOP)
    # falloff away from the light
    ctx.rectangle(-2, -2, w + 4, h + 4)
    ctx.set_source(grad(0, 0, w, h, [(0, (1, 1, 1, 0.06)), (0.45, (0, 0, 0, 0)), (1, (0, 0, 0, 0.28))]))
    ctx.fill()
    # grime, heavier towards the bottom where dirt collects
    for _ in range(int(w * h * 0.55)):
        x, y = rnd.uniform(-1, w + 1), rnd.uniform(-1, h + 1)
        if rnd.random() > 0.35 + 0.65 * (y / h):
            continue
        ctx.arc(x, y, rnd.uniform(0.15, 0.7), 0, 2 * math.pi)
        ctx.set_source_rgba(*rgb(rnd.choice(["#000000", "#2a2016", "#4a3a26"]), rnd.uniform(0.04, 0.16)))
        ctx.fill()
    # pale chips and scuffs
    for _ in range(int(w * h * 0.05)):
        x, y = rnd.uniform(0, w), rnd.uniform(0, h)
        ctx.arc(x, y, rnd.uniform(0.12, 0.35), 0, 2 * math.pi)
        ctx.set_source_rgba(1, 1, 1, rnd.uniform(0.06, 0.2))
        ctx.fill()
    ctx.restore()


def render(fn, unit, icon, path, pad):
    """Draws one item at `unit` px per design unit, with `pad` design units of empty margin all round."""
    probe = cairo.ImageSurface(cairo.FORMAT_ARGB32, 1, 1)
    w, h = fn(cairo.Context(probe), random.Random(0), icon)
    surf = cairo.ImageSurface(cairo.FORMAT_ARGB32, int((w + 2 * pad) * unit), int((h + 2 * pad) * unit))
    ctx = cairo.Context(surf)
    ctx.scale(unit, unit)
    ctx.translate(pad, pad)
    rnd = random.Random(zlib.crc32(fn.__name__.encode()))
    fn(ctx, rnd, icon)
    weather(ctx, rnd, w, h)
    surf.write_to_png(path)
    return w, h


def im(*args):
    subprocess.run(["convert", *args], check=True)


def outline(src, dst):
    # A one-pixel dark rim: the item's alpha grown by one pixel, drawn under the item.
    im(src, "(", "+clone", "-alpha", "extract", "-morphology", "Dilate", "Diamond:1",
       "-background", OUTLINE, "-alpha", "shape", "-channel", "A", "-evaluate", "multiply", "0.92", "+channel", ")",
       "+swap", "-compose", "Over", "-composite", dst)


def main():
    tmp = tempfile.mkdtemp(prefix="eeart_")
    icons, worlds = [], []
    for name, fn, rot in ITEMS:
        # inventory icon
        raw = os.path.join(tmp, name + "_icon_raw.png")
        render(fn, ICON_UNIT, True, raw, 6)
        fit = ICON_FIT - 2
        cell = os.path.join(tmp, name + "_icon_fit.png")
        im(raw, "-background", "none", "-rotate", str(rot), "-trim", "+repage",
           "-filter", "Lanczos", "-resize", f"{fit}x{fit}", "-unsharp", "0x0.6+0.5+0",
           "-gravity", "center", "-extent", f"{ICON}x{ICON}", cell)
        out = os.path.join(tmp, name + "_icon.png")
        outline(cell, out)
        icons.append(out)
        # world sprite at its design size, plus a pixel of room for the outline
        raw = os.path.join(tmp, name + "_world_raw.png")
        w, h = render(fn, WORLD_SS, False, raw, 0)
        sized = os.path.join(tmp, name + "_world_sized.png")
        im(raw, "-filter", "Lanczos", "-resize", f"{w}x{h}!", "-unsharp", "0x0.5+0.4+0",
           "-bordercolor", "none", "-border", "1", sized)
        out = os.path.join(tmp, name + "_world.png")
        outline(sized, out)
        worlds.append((name, out, w + 2, h + 2))

    # Sheet: a row of icons, then the world sprites packed left to right under it.
    sheet_w = ICON * len(ITEMS)
    x, y, row_h = 0, ICON, 0
    rects = {}
    for name, path, w, h in worlds:
        if x + w > sheet_w:
            x, y, row_h = 0, y + row_h + 2, 0
        rects[name] = (x, y, w, h)
        x += w + 2
        row_h = max(row_h, h)
    sheet_h = y + row_h
    sheet_h = 1 << (sheet_h - 1).bit_length()
    args = ["-size", f"{sheet_w}x{sheet_h}", "xc:none"]
    for i, p in enumerate(icons):
        args += [p, "-geometry", f"+{i * ICON}+0", "-composite"]
    for name, path, w, h in worlds:
        rx, ry, _, _ = rects[name]
        args += [path, "-geometry", f"+{rx}+{ry}", "-composite"]
    im(*args, "-define", "png:color-type=6", "-strip", OUT)

    print(f"wrote {os.path.relpath(OUT)} ({sheet_w}x{sheet_h})")
    for i, (name, _, _) in enumerate(ITEMS):
        rx, ry, w, h = rects[name]
        print(f"{name:16s} icon {i * ICON},0,{ICON},{ICON}   sprite {rx},{ry},{w},{h}")


if __name__ == "__main__":
    main()

"""Builds every UI bitmap. Run from the repository root: python3 -I tools/make_assets.py"""
import math
from PIL import Image, ImageDraw, ImageFilter
OUT = "NuxieShell/Assets/"
S = 4  # supersampling

src = Image.open("tools/orb-source.png").convert("RGBA")
for name, cx in (("orb_normal", 263), ("orb_hover", 733), ("orb_pressed", 1204)):
    r = 209
    tile = src.crop((cx - r, 580 - r, cx + r, 580 + r))
    mask = Image.new("L", (r * 2 * S, r * 2 * S), 0)
    ImageDraw.Draw(mask).ellipse((S * 2, S * 2, r * 2 * S - S * 2, r * 2 * S - S * 2), fill=255)
    tile.putalpha(mask.resize(tile.size, Image.LANCZOS))
    tile.resize((112, 112), Image.LANCZOS).save(OUT + name + ".png")

def vgrad(w, h, stops):
    col = Image.new("RGBA", (1, h))
    for y in range(h):
        t = y / max(1, h - 1)
        for (a, ca), (b, cb) in zip(stops, stops[1:]):
            if a <= t <= b:
                k = (t - a) / (b - a) if b > a else 0
                col.putpixel((0, y), tuple(round(ca[i] + (cb[i] - ca[i]) * k) for i in range(4)))
                break
    return col.resize((w, h))

def skin(name, stops, edge, inner, r=7, w=48, h=48):
    mask = Image.new("L", (w * S, h * S), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, w * S - 1, h * S - 1), r * S, fill=255)
    out = Image.new("RGBA", (w, h))
    out.paste(vgrad(w, h, stops), (0, 0), mask.resize((w, h), Image.LANCZOS))
    line = Image.new("RGBA", (w * S, h * S))
    d = ImageDraw.Draw(line)
    d.rounded_rectangle((0, 0, w * S - 1, h * S - 1), r * S, outline=edge, width=S)
    d.rounded_rectangle((S, S, w * S - 1 - S, h * S - 1 - S), max(0, r - 1) * S, outline=inner, width=S)
    out.alpha_composite(line.resize((w, h), Image.LANCZOS))
    out.save(OUT + name + ".png")

def glass(top, mid, low, bot):
    return [(0, top), (0.48, mid), (0.5, low), (1, bot)]

skin("btn", glass((70,86,122,150), (34,44,72,160), (10,14,28,175), (26,36,66,175)), (0,0,0,200), (150,175,230,70))
skin("btn_hover", glass((150,185,245,215), (74,108,180,205), (30,52,110,215), (70,130,220,230)), (5,10,30,230), (210,232,255,150))
skin("btn_down", glass((12,18,38,230), (18,26,52,230), (28,30,70,230), (96,70,160,235)), (0,0,0,240), (130,120,210,90))
skin("panel", glass((52,62,92,240), (22,28,48,242), (10,12,24,244), (14,18,34,246)), (0,0,0,240), (140,165,225,90), r=10, w=96, h=96)
skin("inset", [(0,(4,6,14,190)), (1,(12,16,32,190))], (0,0,0,220), (110,130,190,55))
skin("taskbar", glass((88,102,140,228), (34,42,68,232), (6,8,18,238), (20,26,52,242)), (0,0,0,0), (0,0,0,0), r=1, w=32, h=56)
skin("sidebar", [(0,(30,38,66,185)), (.5,(8,10,22,195)), (1,(20,16,44,205))], (0,0,0,200), (130,155,215,60), r=2, w=64, h=256)
skin("meter", glass((200,240,255,255), (90,170,255,255), (60,90,220,255), (190,110,240,255)), (0,0,0,0), (255,255,255,60), r=4, w=32, h=12)

# Clock: cut from the sprite drawn by the project owner. Every layer is a 148 px square
# with the pivot in the middle, so WPF only has to rotate it.
clock = Image.open("tools/clock-source.png").convert("RGBA")
R = 369  # radius of the dial in the sprite

def circle_cut(cx, cy, r):
    tile = clock.crop((cx - r, cy - r, cx + r, cy + r))
    m = Image.new("L", (r * 2 * S, r * 2 * S), 0)
    ImageDraw.Draw(m).ellipse((S, S, r * 2 * S - S, r * 2 * S - S), fill=255)
    tile.putalpha(m.resize(tile.size, Image.LANCZOS))
    return tile

def layer(tile, x, y, name):
    canvas = Image.new("RGBA", (R * 2, R * 2))
    canvas.alpha_composite(tile, (x, y))
    canvas.resize((148, 148), Image.LANCZOS).save(OUT + name + ".png")

def hand(name, pivot, tip, half, ring):
    px, py = pivot
    m = Image.new("L", (clock.width * S, clock.height * S), 0)
    d = ImageDraw.Draw(m)
    d.line((px * S, py * S, tip[0] * S, tip[1] * S), fill=255, width=half * 2 * S)
    d.ellipse(((tip[0] - half) * S, (tip[1] - half) * S, (tip[0] + half) * S, (tip[1] + half) * S), fill=255)
    d.ellipse(((px - ring) * S, (py - ring) * S, (px + ring) * S, (py + ring) * S), fill=255)
    cut = clock.copy()
    cut.putalpha(m.resize(clock.size, Image.LANCZOS))
    angle = math.degrees(math.atan2(px - tip[0], py - tip[1]))  # lean to the left of vertical
    cut = cut.rotate(-angle, center=pivot, resample=Image.BICUBIC)
    layer(cut.crop((px - R, py - R, px + R, py + R)), 0, 0, name)

layer(circle_cut(434, 609, R), 0, 0, "clock_face")
hand("hand_hour", (1055, 816), (1013, 571), 11, 21)
hand("hand_min", (1112, 818), (1111, 504), 13, 21)
hand("hand_sec", (1191, 818), (1192, 468), 6, 15)  # narrow mask drops the ragged red fringe
layer(circle_cut(912, 643, 29), R - 29, R - 29, "clock_cap")

def icon(name, draw):
    im = Image.new("RGBA", (16 * S, 16 * S))
    draw(ImageDraw.Draw(im))
    im.resize((16, 16), Image.LANCZOS).save(OUT + name + ".png")

icon("arrow", lambda d: d.polygon([(5*S, 3*S), (12*S, 8*S), (5*S, 13*S)], fill=(225,235,255,255)))

def lens(d):
    d.line((10*S, 10*S, 14*S, 14*S), fill=(170,190,235,255), width=3*S)
    d.ellipse((2*S, 2*S, 11*S, 11*S), fill=(60,110,200,255), outline=(210,225,255,255), width=2*S)
icon("search", lens)

skin("pane", [(0,(58,66,94,246)), (1,(34,40,62,248))], (0,0,0,230), (170,190,240,90), r=6)

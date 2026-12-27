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

def disc(n, fill, grow=0):
    im = Image.new("RGBA", (n, n))
    ImageDraw.Draw(im).ellipse((grow, grow, n - 1 - grow, n - 1 - grow), fill=fill)
    return im

n = 130 * S
face = disc(n, (150,170,215,255))
face.alpha_composite(disc(n, (20,26,48,255), 3*S))
face.alpha_composite(disc(n, (38,52,96,255), 8*S).filter(ImageFilter.GaussianBlur(S)))
d = ImageDraw.Draw(face)
for i in range(60):
    a = math.radians(i * 6); o = n/2 - 11*S; l = (9 if i % 5 == 0 else 3) * S
    d.line((n/2+math.sin(a)*o, n/2-math.cos(a)*o, n/2+math.sin(a)*(o-l), n/2-math.cos(a)*(o-l)),
           fill=(225,235,255,255 if i % 5 == 0 else 130), width=(2 if i % 5 == 0 else 1)*S)
shine = Image.new("RGBA", (n, n))
ImageDraw.Draw(shine).ellipse((n*.14, n*.05, n*.86, n*.52), fill=(255,255,255,38))
face.alpha_composite(shine.filter(ImageFilter.GaussianBlur(2*S)))
face.resize((130, 130), Image.LANCZOS).save(OUT + "clock_face.png")
for name, length, width, color in (("hand_hour", 33, 5, (235,240,255,255)), ("hand_min", 48, 3, (170,215,255,255))):
    h = Image.new("RGBA", (n, n)); d = ImageDraw.Draw(h)
    d.line((n/2, n/2+9*S, n/2, n/2-length*S), fill=color, width=width*S)
    d.ellipse((n/2-5*S, n/2-5*S, n/2+5*S, n/2+5*S), fill=(230,130,240,255))
    h.resize((130, 130), Image.LANCZOS).save(OUT + name + ".png")

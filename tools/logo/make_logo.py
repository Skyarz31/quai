"""Draws the Wander logo (tools/logo → src/Wander/Resources/wander.ico + wander.png). Needs Pillow: python make_logo.py <out_dir>"""
import sys, os
from PIL import Image, ImageDraw, ImageFilter, ImageChops

S = 1024
SS = 2                      # supersampling
W = S * SS

def lerp(a, b, t): return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))

def gradient(size, c0, c1, angle_diag=True):
    g = Image.new("RGBA", (size, size))
    px = g.load()
    for y in range(size):
        for x in range(size):
            t = (x + y) / (2 * size - 2) if angle_diag else y / (size - 1)
            px[x, y] = lerp(c0, c1, t)
    return g

DY = -66
def rr(d, box, r, fill):
    b = [box[0], box[1] + DY, box[2], box[3] + DY]
    d.rounded_rectangle([v * SS for v in b], radius=r * SS, fill=fill)

def build():
    img = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    # tile: squircle-ish rounded square with a blue gradient
    tile = gradient(W // 4, (255, 160, 176, 255), (226, 84, 112, 255)).resize((W, W), Image.BILINEAR)
    mask = Image.new("L", (W, W), 0)
    ImageDraw.Draw(mask).rounded_rectangle([40 * SS, 40 * SS, (S - 40) * SS, (S - 40) * SS], radius=232 * SS, fill=255)
    img.paste(tile, (0, 0), mask)
    # soft top highlight: a smooth fade, no visible edge
    ramp = Image.new("L", (1, 256))
    for y in range(256): ramp.putpixel((0, y), int(60 * max(0.0, 1 - y / 150)))
    ramp = ramp.resize((W, W), Image.BILINEAR)
    hl = Image.new("RGBA", (W, W), (255, 255, 255, 0))
    hl.putalpha(ImageChops.multiply(ramp, mask))
    img = Image.alpha_composite(img, hl)

    # shadow under the folder
    sh = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    ds = ImageDraw.Draw(sh)
    rr(ds, (238, 420, 786, 790), 76, (110, 20, 50, 110))
    sh = sh.filter(ImageFilter.GaussianBlur(26 * SS)).transform(sh.size, Image.AFFINE, (1, 0, 0, 0, 1, -22 * SS))
    img = Image.alpha_composite(img, sh)

    d = ImageDraw.Draw(img)
    # folder: back panel with its tab (slightly translucent), then the front panel
    rr(d, (232, 292, 520, 470), 62, (255, 255, 255, 214))      # tab
    rr(d, (232, 348, 792, 760), 74, (255, 255, 255, 214))      # back
    # front panel in a soft white→light-blue gradient
    front = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    fm = Image.new("L", (W, W), 0)
    ImageDraw.Draw(fm).rounded_rectangle([232 * SS, (430 + DY) * SS, 792 * SS, (770 + DY) * SS], radius=74 * SS, fill=255)
    fg = gradient(W // 4, (255, 255, 255, 255), (255, 232, 236, 255), angle_diag=False).resize((W, W), Image.BILINEAR)
    front.paste(fg, (0, 0), fm)
    img = Image.alpha_composite(img, front)

    # the quay: a pink pill under the folder, with a small pink dot (a mooring post)
    d = ImageDraw.Draw(img)
    rr(d, (232, 822, 792, 884), 31, (57, 95, 206, 255))
    return img.resize((S, S), Image.LANCZOS)

if __name__ == "__main__":
    out = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(out, exist_ok=True)
    big = build()
    big.save(os.path.join(out, "wander-1024.png"))
    big.resize((256, 256), Image.LANCZOS).save(os.path.join(out, "wander.png"))
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    big.save(os.path.join(out, "wander.ico"), sizes=[(s, s) for s in sizes])
    print("ok")

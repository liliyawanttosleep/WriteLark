"""Draws the icon (a lark whose wing is a pen nib, over a wavy underline) and writes app.ico, app-512.png and the extension icons."""
import math, os; from PIL import Image, ImageDraw, ImageFilter
R = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); S = 2048; k = S / 100
def curve(*p, n=40):       # start, then cubic pieces (c1, c2, end)
    pts = [p[0]]
    for i in range(1, len(p), 3):
        a, b, c, d = pts[-1], *p[i:i + 3]
        pts += [tuple((1-t)**3*a[j] + 3*(1-t)**2*t*b[j] + 3*(1-t)*t*t*c[j] + t**3*d[j] for j in (0, 1)) for t in [(q+1)/n for q in range(n)]]
    return [(x*k, y*k) for x, y in pts]
def draw(small):
    im = Image.new('RGBA', (S, S)); mask = Image.new('L', (S, S)); ImageDraw.Draw(mask).rounded_rectangle((3*k, 3*k, 97*k, 97*k), 23*k, fill=255)
    top, low = (24, 178, 140), (6, 104, 92); grad = Image.new('RGBA', (1, S)); [grad.putpixel((0, y), tuple(int(a + (b - a) * y / S) for a, b in zip(top, low)) + (255,)) for y in range(S)]
    im.paste(grad.resize((S, S)), (0, 0), mask); d = ImageDraw.Draw(im); white, dark = (255, 255, 255, 255), (6, 92, 82, 255)
    # body from beak to tail
    d.polygon(curve((87, 31), (80, 28), (78, 20), (67, 20), (55, 20), (51, 30), (46, 37), (38, 46), (24, 50), (11, 52), (18, 57), (25, 59), (30, 59), (36, 69), (52, 71), (62, 64), (73, 56), (75, 44), (77, 37), (80, 35), (84, 33), (87, 31)), fill=white)
    d.ellipse((66*k, 27*k, 71*k, 32*k), fill=dark)
    # wing: a pen nib with slit and hole
    d.polygon(curve((60, 36), (62, 46), (56, 55), (46, 57), (38, 58.5), (30, 57), (24, 61.5), (30, 50), (44, 40), (60, 36)), fill=(255, 196, 77, 255))
    if not small: d.line([(26*k, 60*k), (47*k, 48*k)], fill=dark, width=int(1.5*k)); d.ellipse((45.4*k, 45*k, 50*k, 49.6*k), fill=dark)
    # wavy underline
    w = 7 if small else 4.6; pts = [((20 + t*60)*k, (81 + 3.4*math.sin(t*math.pi*(4 if small else 6)))*k) for t in [i/300 for i in range(301)]]
    for x, y in pts: d.ellipse((x - w*k/2, y - w*k/2, x + w*k/2, y + w*k/2), fill=white)
    return im
big, small = draw(False), draw(True); get = lambda n: (small if n <= 32 else big).resize((n, n), Image.LANCZOS)
get(512).save(f'{R}/assets/app-512.png'); sizes = [16, 20, 24, 32, 48, 64, 128, 256]; get(256).save(f'{R}/assets/app.ico', sizes=[(n, n) for n in sizes], append_images=[get(n) for n in sizes[:-1]])
os.makedirs(f'{R}/extension/icons', exist_ok=True); [get(n).save(f'{R}/extension/icons/{n}.png') for n in (16, 32, 48, 128)]
sheet = Image.new('RGBA', (900, 530), 'white'); sheet.paste(get(512), (8, 8), get(512)); [sheet.paste(get(n), (540 + i % 2 * 150, 20 + i // 2 * 150), get(n)) for i, n in enumerate((128, 64, 32, 16))]; sheet.save(f'{R}/artifacts/reports/icon.png')

"""Draws the KreatonText icon: a page of text with a large lowercase t on top, in the JetBrains Mono that comes with the app.
Writes KreatonText.ico (every Windows size) and KreatonText.png to src/KreatonText/Assets.
Needs Python with Pillow:  python tools/make_icon.py"""
from pathlib import Path
from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

S = 1024  # master canvas; each size is resampled from it
ASSETS = Path(__file__).resolve().parent.parent / "src" / "KreatonText" / "Assets"
FROM, MID, TO = (92, 92, 255), (176, 64, 226), (255, 116, 92)  # the colours of the t, top left to bottom right
PAPER, EDGE, FOLD, LINE = (250, 250, 253), (112, 104, 160), (206, 203, 228), (176, 178, 200)


def gradient():
    ramp = Image.new("RGB", (256, 1))
    for x in range(256):
        a, b, f = (FROM, MID, x / 128) if x < 128 else (MID, TO, (x - 128) / 127)
        ramp.putpixel((x, 0), tuple(round(p + (q - p) * f) for p, q in zip(a, b)))
    across = Image.linear_gradient("L").resize((S, S))
    diagonal = ImageChops.add(across, across.transpose(Image.ROTATE_90).transpose(Image.FLIP_LEFT_RIGHT), scale=2)
    # map the part the t covers to the whole ramp
    level = diagonal.point(lambda v: max(0, min(255, round((v - 60) * 255 / 140))))
    return Image.merge("RGB", [level.point([ramp.getpixel((i, 0))[c] for i in range(256)]) for c in range(3)])


def draw(size):
    small, tiny = size <= 32, size <= 20
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    # The page, with the top right corner folded down
    left, top, right, bottom = (64, 16, 960, 1008) if small else (112, 32, 912, 992)
    fold, r, w = (250, 60, 1024 // size) if small else (220, 80, 26)
    page = Image.new("L", (S, S), 0)
    p = ImageDraw.Draw(page)
    p.rounded_rectangle((left, top, right, bottom), r, fill=255)
    p.polygon([(right - fold, top - 1), (right + 1, top - 1), (right + 1, top + fold)], fill=0)
    img.paste(EDGE, mask=page)
    inner = page.filter(ImageFilter.MinFilter(2 * (w // 2) + 1)).filter(ImageFilter.MinFilter(2 * (w // 2) + 1))
    img.paste(PAPER, mask=inner)
    d.polygon([(right - fold, top), (right - fold, top + fold), (right, top + fold)], fill=EDGE)
    d.polygon([(right - fold + w, top + w * 2.4), (right - fold + w, top + fold - w), (right - w * 2.4, top + fold - w)], fill=FOLD)

    # Lines of text, broken off where the t stands
    if not tiny:
        rows = ((150, 300, 640), (150, 300, 810), (690, 850, 640)) if small else \
               ((196, 344, 262), (196, 344, 622), (640, 800, 622), (196, 344, 742), (196, 344, 862))
        h = 70 if small else 42
        for x1, x2, y in rows:
            d.rounded_rectangle((x1, y - h / 2, x2, y + h / 2), h / 2, fill=LINE)

    # The t, with a rim of paper that keeps it clear of the lines
    font = ImageFont.truetype(str(ASSETS / "Fonts" / "JetBrainsMono-Bold.ttf"), 1080 if small else 960)
    bold = 26 if small else 18
    box = d.textbbox((0, 0), "t", font=font)
    at = (S / 2 - (box[0] + box[2]) / 2, (560 if small else 545) - (box[1] + box[3]) / 2)
    rim, letter = Image.new("L", (S, S), 0), Image.new("L", (S, S), 0)
    ImageDraw.Draw(rim).text(at, "t", font=font, fill=255, stroke_width=bold + 30, stroke_fill=255)
    ImageDraw.Draw(letter).text(at, "t", font=font, fill=255, stroke_width=bold, stroke_fill=255)
    img.paste(PAPER, mask=ImageChops.multiply(rim, inner))
    img.paste(gradient(), mask=letter)
    return img.resize((size, size), Image.LANCZOS)


if __name__ == "__main__":
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    frames = [draw(n) for n in sizes]
    frames[-1].save(ASSETS / "KreatonText.png")
    frames[-1].save(ASSETS / "KreatonText.ico", sizes=[(n, n) for n in sizes], append_images=frames[:-1])

#!/usr/bin/env python3
"""Generate the ClosePip application icon (multi-resolution .ico + preview png)."""

from __future__ import annotations

import argparse
from pathlib import Path

from PIL import Image, ImageDraw


def render(size: int) -> Image.Image:
    # Supersample so the small tray sizes stay crisp.
    s = size * 4
    scale = s / 256.0

    def p(value: float) -> int:
        return round(value * scale)

    def box(x0, y0, x1, y1):
        return (p(x0), p(y0), p(x1), p(y1))

    image = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)

    # Rounded blue tile with a subtle top-to-bottom gradient.
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle(box(8, 8, 248, 248), radius=p(54), fill=255)
    gradient = Image.new("RGBA", (s, s))
    top = (37, 99, 235)
    bottom = (29, 78, 216)
    gd = ImageDraw.Draw(gradient)
    for y in range(s):
        t = y / max(1, s - 1)
        color = tuple(round(top[i] + (bottom[i] - top[i]) * t) for i in range(3)) + (255,)
        gd.line([(0, y), (s, y)], fill=color)
    image.paste(gradient, (0, 0), mask)
    draw = ImageDraw.Draw(image)

    # Monitor outline and stand.
    white = (255, 255, 255, 255)
    stroke = max(p(14), 5)  # keep the tray-size outline readable
    draw.rounded_rectangle(box(42, 52, 214, 174), radius=p(18), outline=white, width=stroke)
    draw.line([(p(128), p(174)), (p(128), p(198))], fill=white, width=stroke)
    draw.line([(p(86), p(201)), (p(170), p(201))], fill=white, width=stroke)

    # Small PiP tile with an X: "close the picture-in-picture window".
    orange = (251, 146, 60, 255)
    draw.rounded_rectangle(box(130, 104, 204, 160), radius=p(11), fill=orange)
    x0, y0, x1, y1 = p(151), p(119), p(183), p(145)
    x_stroke = max(p(10), 4)
    draw.line([(x0, y0), (x1, y1)], fill=(255, 255, 255, 255), width=x_stroke)
    draw.line([(x1, y0), (x0, y1)], fill=(255, 255, 255, 255), width=x_stroke)

    return image.resize((size, size), Image.Resampling.LANCZOS)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", default=str(Path(__file__).resolve().parents[1] / "src" / "ClosePip" / "Resources"))
    args = parser.parse_args()
    out = Path(args.output_dir)
    out.mkdir(parents=True, exist_ok=True)
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    images = [render(size) for size in sizes]
    images[-1].save(
        out / "AppIcon.ico",
        format="ICO",
        sizes=[(s, s) for s in sizes],
        append_images=images[:-1],
    )
    images[-1].save(out / "AppIcon.png", format="PNG")
    print(f"Wrote {out / 'AppIcon.ico'} ({', '.join(str(s) for s in sizes)})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

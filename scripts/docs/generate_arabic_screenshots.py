"""Build numbered, arrow-annotated copies of the UI screenshots for the Arabic guide.

Only digits and arrows are drawn onto the images; all Arabic explanations live in the
HTML guide so the rendering does not depend on Arabic shaping in Pillow.
"""
from __future__ import annotations

from dataclasses import dataclass, field
from pathlib import Path
from typing import Iterable

from PIL import Image, ImageDraw, ImageFont


ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "docs" / "screenshots" / "raw"
OUTPUT = ROOT / "docs" / "screenshots" / "annotated"
OUTPUT.mkdir(parents=True, exist_ok=True)

LEFT, TOP, RIGHT, BOTTOM = 150, 115, 150, 110
BG = (246, 248, 251, 255)
INK = (11, 31, 58, 255)
ACCENT = (255, 183, 3, 255)
WHITE = (255, 255, 255, 255)
FONT_PATH = Path("C:/Windows/Fonts/segoeuib.ttf")


@dataclass
class Callout:
    number: int
    target: tuple[int, int]                 # coordinates in the source screenshot
    marker: tuple[float, float]             # coordinates relative to the source screenshot (may be in the margin)
    radius: int = 24
    via: list[tuple[int, int]] = field(default_factory=list)
    head: int = 17


def build(original: str, output: str, callouts: Iterable[Callout]) -> None:
    src = Image.open(SOURCE / original).convert("RGBA")
    width, height = src.size
    canvas = Image.new("RGBA", (width + LEFT + RIGHT, height + TOP + BOTTOM), BG)
    canvas.alpha_composite(src, (LEFT, TOP))
    draw = ImageDraw.Draw(canvas)

    def to_canvas(p: tuple[float, float]) -> tuple[float, float]:
        return (LEFT + p[0], TOP + p[1])

    def arrow(points: list[tuple[float, float]], radius: int, head: int) -> None:
        # Trim the first segment so it starts at the marker's edge.
        start, nxt = points[0], points[1]
        dx, dy = nxt[0] - start[0], nxt[1] - start[1]
        length = max((dx * dx + dy * dy) ** 0.5, 1.0)
        start_edge = (start[0] + dx / length * (radius - 1), start[1] + dy / length * (radius - 1))

        # Shorten the last segment so the line ends under the arrow head.
        prev, tip = points[-2], points[-1]
        dx2, dy2 = tip[0] - prev[0], tip[1] - prev[1]
        length2 = max((dx2 * dx2 + dy2 * dy2) ** 0.5, 1.0)
        ux, uy = dx2 / length2, dy2 / length2
        line_end = (tip[0] - ux * (head - 2), tip[1] - uy * (head - 2))
        line_points = [start_edge, *points[1:-1], line_end]

        # Navy halo under a bright gold line keeps arrows visible on both dark and light UI.
        draw.line(line_points, fill=INK, width=8, joint="curve")
        draw.line(line_points, fill=ACCENT, width=4, joint="curve")

        # Arrow head with a dark border and gold fill.
        px, py = -uy, ux
        base_x, base_y = tip[0] - ux * head, tip[1] - uy * head
        outer_half = head * 0.62
        outer = [
            tip,
            (base_x + px * outer_half, base_y + py * outer_half),
            (base_x - px * outer_half, base_y - py * outer_half),
        ]
        inner_half = head * 0.40
        inner_base_x, inner_base_y = tip[0] - ux * (head - 4), tip[1] - uy * (head - 4)
        inner = [
            tip,
            (inner_base_x + px * inner_half, inner_base_y + py * inner_half),
            (inner_base_x - px * inner_half, inner_base_y - py * inner_half),
        ]
        draw.polygon(outer, fill=INK)
        draw.polygon(inner, fill=ACCENT)

    # Draw all arrows first so marker discs sit cleanly on top of their tails.
    for callout in callouts:
        points = [to_canvas(callout.marker)]
        points.extend(to_canvas(p) for p in callout.via)
        points.append(to_canvas(callout.target))
        arrow(points, callout.radius, callout.head)

    for callout in callouts:
        cx, cy = to_canvas(callout.marker)
        r = callout.radius
        # Soft shadow below the disc.
        draw.ellipse((cx - r + 1, cy - r + 3, cx + r + 1, cy + r + 3), fill=(11, 31, 58, 55))
        draw.ellipse((cx - r, cy - r, cx + r, cy + r), fill=ACCENT, outline=INK, width=3)
        font = ImageFont.truetype(str(FONT_PATH), int(r * 1.08))
        draw.text((cx, cy - 1), str(callout.number), font=font, fill=INK, anchor="mm")

    canvas.convert("RGB").save(OUTPUT / output, optimize=True)
    print(f"{original} -> screenshots/annotated/{output}  ({canvas.width}x{canvas.height})")


RIGHT_EDGE = 1290
LEFT_EDGE = -80


def build_all() -> None:
    build("environments.png", "01-app-overview.png", [
        Callout(1, (752, 53), (800, -65)),
        Callout(2, (871, 53), (1015, -65)),
        Callout(3, (1018, 53), (1195, -65)),
        Callout(4, (28, 97), (LEFT_EDGE, 97)),
        Callout(5, (298, 146), (RIGHT_EDGE, 146)),
        Callout(6, (499, 184), (560, 185), radius=18, head=12),
        Callout(7, (118, 219), (150, 525)),
        Callout(8, (34, 672), (LEFT_EDGE, 672)),
        Callout(9, (22, 816), (112, 930)),
        Callout(10, (1038, 828), (RIGHT_EDGE, 907), radius=23),
        Callout(11, (1155, 828), (RIGHT_EDGE, 811), radius=23),
    ])
    build("environments.png", "02-environment-fields.png", [
        Callout(1, (1158, 220), (RIGHT_EDGE, 300)),
        Callout(2, (1158, 282), (RIGHT_EDGE, 380)),
        Callout(3, (566, 386), (650, 386), radius=18, head=12),
        Callout(4, (1158, 443), (RIGHT_EDGE, 580)),
        Callout(5, (1158, 550), (RIGHT_EDGE, 690)),
    ])
    build("actions.png", "03-actions.png", [
        Callout(1, (366, 222), (325, 222), radius=18, head=11),
        Callout(2, (541, 222), (493, 222), radius=18, head=11),
        Callout(3, (696, 222), (665, 222), radius=18, head=11),
        Callout(4, (900, 222), (840, 222), radius=18, head=11),
        Callout(5, (1067, 222), (1015, 222), radius=18, head=11),
        Callout(6, (1160, 742), (RIGHT_EDGE, 742)),
    ])
    build("layout.png", "04-layout.png", [
        Callout(1, (73, 386), (LEFT_EDGE, 480)),
        Callout(2, (455, 345), (543, 315), radius=18, head=12),
        Callout(3, (1172, 217), (RIGHT_EDGE, 217)),
        Callout(4, (245, 648), (245, 609), radius=18, head=12),
        Callout(5, (575, 648), (575, 609), radius=18, head=12),
        Callout(6, (823, 648), (823, 609), radius=18, head=12),
        Callout(7, (1018, 648), (1018, 609), radius=18, head=12),
        Callout(8, (88, 694), (LEFT_EDGE, 765)),
        Callout(9, (714, 682), (714, 609), radius=18, head=12),
    ])
    build("quick-targets.png", "05-quick-targets.png", [
        Callout(1, (118, 219), (150, 510)),
        Callout(2, (34, 672), (LEFT_EDGE, 672)),
        Callout(3, (1160, 220), (RIGHT_EDGE, 300)),
        Callout(4, (1178, 257), (RIGHT_EDGE, 382)),
        Callout(5, (1165, 314), (RIGHT_EDGE, 460)),
        Callout(6, (1165, 348), (RIGHT_EDGE, 530)),
        Callout(7, (1165, 415), (RIGHT_EDGE, 605)),
    ])
    build("settings.png", "06-settings.png", [
        Callout(1, (1155, 220), (RIGHT_EDGE, 290), radius=21),
        Callout(2, (1155, 278), (RIGHT_EDGE, 360), radius=21),
        Callout(3, (1155, 312), (RIGHT_EDGE, 430), radius=21),
        Callout(4, (1155, 346), (RIGHT_EDGE, 500), radius=21),
        Callout(5, (1155, 381), (RIGHT_EDGE, 570), radius=21),
        Callout(6, (1155, 455), (RIGHT_EDGE, 640), radius=21),
        Callout(7, (1155, 489), (RIGHT_EDGE, 710), radius=21),
        Callout(8, (1150, 585), (RIGHT_EDGE, 780), radius=21),
        Callout(9, (1178, 601), (RIGHT_EDGE, 850), radius=21),
        Callout(10, (1155, 635), (RIGHT_EDGE, 920), radius=21),
        Callout(11, (38, 717), (LEFT_EDGE, 850), radius=22),
    ])


if __name__ == "__main__":
    build_all()

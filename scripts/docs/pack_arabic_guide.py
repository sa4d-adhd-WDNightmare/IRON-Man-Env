"""Pack the Arabic HTML guide and its annotated screenshots into one offline HTML file."""
from __future__ import annotations

import base64
import re
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
TEMPLATE = ROOT / "scripts" / "docs" / "arabic_guide.template.html"
SHOTS = ROOT / "docs" / "screenshots" / "annotated"
OUTPUT = ROOT / "docs" / "IRON-Man-Env-Guide.ar.html"

IMAGES = {
    "IMG_01": "01-app-overview.png",
    "IMG_02": "02-environment-fields.png",
    "IMG_03": "03-actions.png",
    "IMG_04": "04-layout.png",
    "IMG_05": "05-quick-targets.png",
    "IMG_06": "06-settings.png",
}


def main() -> None:
    html = TEMPLATE.read_text(encoding="utf-8")
    for token, filename in IMAGES.items():
        placeholder = "{{" + token + "}}"
        if html.count(placeholder) != 1:
            raise SystemExit(f"Expected exactly one {placeholder} in the template.")
        data = base64.b64encode((SHOTS / filename).read_bytes()).decode("ascii")
        html = html.replace(placeholder, "data:image/png;base64," + data)
    leftovers = re.findall(r"\{\{[A-Z0-9_]+\}\}", html)
    if leftovers:
        raise SystemExit("Unresolved template placeholders: " + ", ".join(sorted(set(leftovers))))
    OUTPUT.write_text(html, encoding="utf-8", newline="\n")
    print(f"Wrote {OUTPUT.relative_to(ROOT)} ({OUTPUT.stat().st_size:,} bytes, self-contained)")


if __name__ == "__main__":
    main()

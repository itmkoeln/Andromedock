"""Zeichnet die Bilder des Installers aus dem Logo. Nur nach einer Änderung am Logo nötig.

    rsvg-convert -w 1024 src/Andromedock.App/Assets/logo.svg -o logo.png
    python installer/make-images.py logo.png
"""
import pathlib, sys
from PIL import Image

logo = Image.open(sys.argv[1]).convert("RGBA")
here = pathlib.Path(__file__).parent


def save(name, size, background, width, top):
    image = Image.new("RGB", size)
    for y in range(size[1]):
        part = y / (size[1] - 1)
        image.paste(tuple(round(a + (b - a) * part) for a, b in zip(*background)), (0, y, size[0], y + 1))
    small = logo.resize((width, width), Image.LANCZOS)
    image.paste(small, ((size[0] - width) // 2, top), small)
    image.save(here / name)


night = ((42, 53, 99), (16, 19, 28))  # Verlauf des Logos
# Inno Setup nimmt je nach Skalierung von Windows das passende Bild.
for percent, (width, height) in {100: (164, 314), 150: (246, 459), 200: (328, 604)}.items():
    save(f"seite-{percent}.bmp", (width, height), night, width * 6 // 10, height * 3 // 10)
for percent, width in {100: 55, 150: 83, 200: 110}.items():
    save(f"klein-{percent}.bmp", (width, width), ((255, 255, 255), (255, 255, 255)), width - width // 10, width // 20)

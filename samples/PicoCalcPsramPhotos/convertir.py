"""Convertit des images en .RAW 320x320 RGB565 (big endian) pour le PicoCalc.

    pip install pillow numpy
    python convertir.py dossier_source dossier_sortie

Images opaques : recadrage carre centre. Images transparentes : ajustees sur fond noir.
"""
import os, sys
import numpy as np
from PIL import Image, ImageOps

SIZE = 320

def fit(img, color):
    img = ImageOps.contain(img, (SIZE, SIZE), Image.LANCZOS)
    out = Image.new("RGB", (SIZE, SIZE), color)
    pos = ((SIZE - img.width) // 2, (SIZE - img.height) // 2)
    out.paste(img, pos, img if img.mode == "RGBA" else None)
    return out

def prepare(path):
    img = ImageOps.exif_transpose(Image.open(path))
    if img.mode in ("RGBA", "LA", "P"):
        img = img.convert("RGBA")
        if img.getextrema()[3][0] < 255:
            return fit(img, (0, 0, 0))
    img = img.convert("RGB")
    if "canon" in os.path.basename(path).lower() or "41f323f6" in path:
        return fit(img, (255, 255, 255))   # objet sur fond blanc : on ne le coupe pas
    return ImageOps.fit(img, (SIZE, SIZE), Image.LANCZOS)

def to_rgb565(img):
    a = np.asarray(img, dtype=np.float32)
    bayer = np.array([[0,8,2,10],[12,4,14,6],[3,11,1,9],[15,7,13,5]], np.float32) / 16
    t = np.tile(bayer, (SIZE // 4, SIZE // 4))
    q = lambda c, m: np.clip(np.floor(a[..., c] * m / 255 + t), 0, m).astype(np.uint16)
    return ((q(0, 31) << 11) | (q(1, 63) << 5) | q(2, 31)).astype(">u2")

src, dst = sys.argv[1], sys.argv[2]
os.makedirs(dst, exist_ok=True)
files = sorted(f for f in os.listdir(src) if f.lower().endswith((".jpg", ".jpeg", ".png")))
for n, f in enumerate(files, 1):
    name = f"{n:02}.RAW"
    to_rgb565(prepare(os.path.join(src, f))).tofile(os.path.join(dst, name))
    print(f"{f}  ->  {name}")

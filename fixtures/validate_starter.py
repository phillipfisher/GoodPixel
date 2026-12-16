"""Optional independent starter sanity check; requires Pillow. Runtime implementation is C#."""
import hashlib, io, json, uuid, zipfile
from pathlib import Path
from PIL import Image
EXPECTED = {"beginner": (16,8), "easy": (32,12), "medium": (64,18), "hard": (96,24), "expert": (160,32)}
root = Path(__file__).resolve().parents[1] / "assets" / "puzzles"
ids = set()
for label, (dim, colors) in EXPECTED.items():
    path = root / (label + ".goodpixel")
    with zipfile.ZipFile(path) as z:
        assert z.testzip() is None
        assert sorted(z.namelist()) == sorted(["manifest.json", "puzzle.json", "images/original.png"])
        manifest = json.loads(z.read("manifest.json"))
        puzzle = json.loads(z.read("puzzle.json"))
        assert manifest["formatVersion"] == "1.0"
        uid = uuid.UUID(manifest["puzzleId"])
        assert uid not in ids
        ids.add(uid)
        im = Image.open(io.BytesIO(z.read("images/original.png"))).convert("RGBA")
        assert im.size == (dim, dim)
        counts = im.getcolors(maxcolors=dim*dim)
        assert counts and all(a in (0, 255) for _, (_,_,_,a) in counts)
        palette = [c.upper() for c in puzzle["palette"]]
        actual = {"#%02X%02X%02X"%(r,g,b) for _, (r,g,b,a) in counts if a == 255}
        assert len(palette) == colors == len(set(palette))
        assert actual == set(palette)
        n = sum(count for count, (_,_,_,a) in counts if a==255)
        k = len(actual)
        difficulty = next((name for name, max_n, max_k in [("beginner",256,8),("easy",1024,15),("medium",4096,30),("hard",16384,50)] if n<=max_n and k<=max_k), "expert")
        assert difficulty == label
    print(f"{label}: PASS {dim}x{dim}, {colors} colors, {uid} {hashlib.sha256(path.read_bytes()).hexdigest()}")

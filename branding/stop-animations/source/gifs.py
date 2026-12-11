"""Turns the PNG frames from render.mjs into GIFs (or contact sheets for review).

python gifs.py <frames-root> <out-dir> --fps=20      one GIF per job + _showcase.gif
python gifs.py <frames-root> <out-dir> --sheet       one labelled contact sheet per job
"""
import sys, pathlib
from PIL import Image, ImageDraw

root, out = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
out.mkdir(parents=True, exist_ok=True)
sheet = "--sheet" in sys.argv
fps = next((int(a.split("=")[1]) for a in sys.argv if a.startswith("--fps=")), 20)
WIDTH = 300                     # GIF width; frames are 390 x 844
PAPER = (247, 245, 240)


def frames(job):
    return sorted(job.glob("*.png"))


def small(img, w):
    return img.convert("RGB").resize((w, round(img.height * w / img.width)), Image.LANCZOS)


def to_gif(imgs, path, ms):
    # One adaptive palette per frame keeps the sky gradients smooth without dithering (dither triples the size).
    pal = [im.quantize(colors=255, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE) for im in imgs]
    pal[0].save(path, save_all=True, append_images=pal[1:], duration=ms, loop=0)


jobs = sorted(p for p in root.iterdir() if p.is_dir())
if sheet:
    for job in jobs:
        fs = frames(job)
        tw = 195; th = round(844 * tw / 390); cols = 5; rows = -(-len(fs) // cols)
        board = Image.new("RGB", (cols * (tw + 8) + 8, rows * (th + 26) + 8), (40, 40, 48))
        d = ImageDraw.Draw(board)
        for i, f in enumerate(fs):
            x, y = 8 + (i % cols) * (tw + 8), 8 + (i // cols) * (th + 26)
            board.paste(small(Image.open(f), tw), (x, y))
            d.text((x + 4, y + th + 6), f"{f.stem.split('_')[1]} ms", fill=(235, 235, 235))
        board.save(out / f"{job.name}.png")
        print(out / f"{job.name}.png")
    sys.exit(0)

ms = round(1000 / fps)
all_frames = {}
for job in jobs:
    imgs = [small(Image.open(f), WIDTH) for f in frames(job)]
    all_frames[job.name] = imgs
    to_gif(imgs, out / f"{job.name}.gif", ms)
    print(f"{job.name}.gif  {(out / (job.name + '.gif')).stat().st_size // 1024} KB")

# Showcase: all of them side by side, each holding its last frame until the longest ends.
names = [n for n in ["greeting-morning", "greeting-evening", "hush", "tear"] if n in all_frames]
if len(names) > 1:
    w = 220; gap = 18
    sets = [[im.resize((w, round(im.height * w / im.width)), Image.LANCZOS) for im in all_frames[n]] for n in names]
    h = sets[0][0].height
    n = max(len(s) for s in sets)
    show = []
    for i in range(n):
        canvas = Image.new("RGB", (len(sets) * (w + gap) + gap, h + 2 * gap), PAPER)
        for k, s in enumerate(sets):
            canvas.paste(s[min(i, len(s) - 1)], (gap + k * (w + gap), gap))
        show.append(canvas)
    to_gif(show, out / "_showcase.gif", ms)
    print(f"_showcase.gif  {(out / '_showcase.gif').stat().st_size // 1024} KB")

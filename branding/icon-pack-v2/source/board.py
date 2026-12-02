"""Renders icon review boards with headless Chrome. Usage: python3 -I board.py <module> <dict> <out.png> [cols] [dark]"""
import sys, importlib.util, asyncio, pathlib
from playwright.async_api import async_playwright

import os
FONTS = os.environ.get("OC_FONTS", str(pathlib.Path(__file__).resolve().parents[3] / "src/OnCue.UI/wwwroot/brand/fonts"))
ATTR = 'viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"'

def page_html(icons, cols=10, dark=False, accent=None, sizes=(48, 24, 16), title=""):
    bg, card, fg, muted = ("#0E0C20", "#16142E", "#F7F5F0", "#98969F") if dark else ("#F7F5F0", "#FFFFFF", "#16142E", "#5A5868")
    acc = f"--oc-icon-accent:{accent};" if accent else ""
    cells = []
    for name, body in icons.items():
        svgs = "".join(f'<svg width="{s}" height="{s}" {ATTR}>{body}</svg>' for s in sizes)
        cells.append(f'<div class="c"><div class="i">{svgs}</div><span>{name}</span></div>')
    return f"""<!doctype html><html><head><style>
@font-face{{font-family:Inter;src:url(file://{FONTS}/inter-latin-wght-normal.woff2)}}
@font-face{{font-family:Outfit;src:url(file://{FONTS}/outfit-latin-wght-normal.woff2)}}
body{{margin:0;padding:40px;background:{bg};color:{fg};font-family:Inter;{acc}}}
h1{{font-family:Outfit;font-weight:600;font-size:30px;margin:0 0 24px}}
.g{{display:grid;grid-template-columns:repeat({cols},150px);gap:12px}}
.c{{background:{card};border-radius:18px;padding:16px 8px 12px;display:flex;flex-direction:column;align-items:center;gap:10px}}
.i{{display:flex;align-items:flex-end;gap:12px}}
span{{font-size:11px;color:{muted}}}
</style></head><body><h1>{title}</h1><div class="g">{''.join(cells)}</div></body></html>"""

async def shoot(html, out, width=1800):
    async with async_playwright() as p:
        b = await p.chromium.launch(**({"executable_path": os.environ["OC_CHROME"]} if os.environ.get("OC_CHROME") else {}), args=["--allow-file-access-from-files"])
        pg = await b.new_page(viewport={"width": width, "height": 400}, device_scale_factor=1)
        tmp = pathlib.Path(out).resolve().with_suffix(".html")
        tmp.write_text(html)
        await pg.goto("file://" + str(tmp))
        await pg.wait_for_timeout(300)
        await pg.screenshot(path=out, full_page=True)
        await b.close()

if __name__ == "__main__":
    mod_path, dict_name, out = sys.argv[1], sys.argv[2], sys.argv[3]
    cols = int(sys.argv[4]) if len(sys.argv) > 4 else 10
    dark = len(sys.argv) > 5 and sys.argv[5] == "dark"
    accent = sys.argv[6] if len(sys.argv) > 6 else None
    spec = importlib.util.spec_from_file_location("m", mod_path)
    m = importlib.util.module_from_spec(spec); spec.loader.exec_module(m)
    icons = {}
    for d in dict_name.split(","):
        icons.update(getattr(m, d))
    asyncio.run(shoot(page_html(icons, cols, dark, accent, title=dict_name), out, width=cols * 162 + 80))

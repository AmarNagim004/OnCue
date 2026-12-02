import sys, asyncio, pathlib
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import anims
from playwright.async_api import async_playwright
from PIL import Image, ImageChops
CSS = (pathlib.Path(__file__).resolve().parents[1] / 'motion/oncue-motion.css').read_text()
async def main():
    async with async_playwright() as p:
        b = await p.chromium.launch(**({'executable_path': os.environ['OC_CHROME']} if os.environ.get('OC_CHROME') else {})); pg = await b.new_page(viewport={'width': 200, 'height': 200})
        bad = []
        for n, a in anims.A.items():
            vb = "0 0 256 256" if a.get("logo") else "0 0 24 24"
            st = "" if a.get("logo") else 'fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"'
            await pg.set_content(f'<style>{CSS} body{{margin:0;background:#fff;color:#16142E;--oc-icon-accent:#FF4F1A}}</style><svg id="s" class="oc-anim" width="192" height="192" viewBox="{vb}" {st}>{a["markup"]}</svg>')
            await pg.screenshot(path=os.path.join(os.environ.get('TEMP','/tmp'),'rest.png'))
            await pg.evaluate("document.getElementById('s').classList.add('is-playing')")
            await pg.evaluate("document.getElementById('s').getAnimations({subtree:true}).forEach(x=>{x.pause(); x.currentTime = 1e6})")
            await pg.screenshot(path=os.path.join(os.environ.get('TEMP','/tmp'),'end.png'))
            df = ImageChops.difference(Image.open(os.path.join(os.environ.get('TEMP','/tmp'),'rest.png')).convert('L'), Image.open(os.path.join(os.environ.get('TEMP','/tmp'),'end.png')).convert('L'))
            big = sum(1 for v in df.get_flattened_data() if v > 64)
            print(f"{n:15s} {'OK' if big < 40 else 'DIFF'}  pixels>25%: {big}")
            if big >= 40: bad.append(n)
        await b.close(); print('bad:', bad)
asyncio.run(main())

import os
"""Renders motion GIFs by stepping the real CSS animations in headless Chrome.
python3 -I render_motion.py <pack-dir>"""
import sys, asyncio, pathlib, subprocess, shutil, math
sys.path.insert(0, str(pathlib.Path(__file__).parent))
import anims
from playwright.async_api import async_playwright

PACK = pathlib.Path(sys.argv[1]).resolve()
import os
FONTS = os.environ.get("OC_FONTS", str(pathlib.Path(__file__).resolve().parents[3] / "src/OnCue.UI/wwwroot/brand/fonts"))
CSS = (PACK / "motion/oncue-motion.css").read_text()
GIF = PACK / "motion/gif"; GIF.mkdir(parents=True, exist_ok=True)
TMP = pathlib.Path(os.environ.get("TEMP", "/tmp")) / "oncue-frames"; shutil.rmtree(TMP, ignore_errors=True); TMP.mkdir()
FPS = 30
L = dict(bg="#F7F5F0", card="#FFFFFF", fg="#16142E", muted="#5A5868")
D = dict(bg="#0E0C20", card="#16142E", fg="#F7F5F0", muted="#98969F")

def svg(name, size, extra=""):
    a = anims.A[name]
    state = "is-looping" if a["kind"] == "loop" else "is-playing"
    stroke = "" if a.get("logo") else 'fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"'
    vb = "0 0 256 256" if a.get("logo") else "0 0 24 24"
    return (f'<svg class="oc-anim {state} {extra}" data-n="{name}" width="{size}" height="{size}" viewBox="{vb}" {stroke}>{a["markup"]}</svg>')

def period(name):
    a = anims.A[name]
    return a["dur"] if a["kind"] == "loop" else a["dur"] + a.get("hold", 900)

HEAD = f"""<!doctype html><html><head><meta charset="utf-8"><style>
@font-face{{font-family:Inter;src:url(file://{FONTS}/inter-latin-wght-normal.woff2)}}
@font-face{{font-family:Outfit;src:url(file://{FONTS}/outfit-latin-wght-normal.woff2)}}
{CSS}
*{{box-sizing:border-box}} body{{margin:0;font-family:Inter}}
</style></head><body>"""

SEEK = """
window.seek = (t) => {
  document.querySelectorAll('svg.oc-anim').forEach(s => {
    const p = +s.dataset.p, loop = s.dataset.k === 'loop', off = +(s.dataset.o || 0);
    let tt = t - off; if (tt < 0) tt = loop ? tt : 0;
    tt = loop ? tt : (tt % p);
    s.getAnimations({subtree: true}).forEach(a => { a.pause(); a.currentTime = Math.max(0, tt); });
  });
};"""

def annotate(html_body):
    # data-p / data-k on each svg for the seeker
    for n, a in anims.A.items():
        html_body = html_body.replace(f'data-n="{n}"', f'data-n="{n}" data-p="{period(n)}" data-k="{a["kind"]}"')
    return html_body

async def record(page, html, w, h, ms, out, fps=FPS, scale=1, setup=None):
    f = TMP / out.stem; shutil.rmtree(f, ignore_errors=True); f.mkdir()
    await page.set_viewport_size({"width": w, "height": h})
    p = TMP / (out.stem + ".html"); p.write_text(html)
    await page.goto("file://" + str(p)); await page.wait_for_timeout(250)
    await page.evaluate(SEEK)
    n = max(1, round(ms / 1000 * fps))
    for i in range(n):
        t = i * 1000 / fps
        await page.evaluate(f"seek({t})")
        if setup:
            await page.evaluate(f"frame({t})")
        await page.screenshot(path=str(f / f"{i:04d}.png"))
    vf = f"fps={fps}" + (f",scale=iw*{scale}:-1:flags=lanczos" if scale != 1 else "")
    subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-framerate", str(fps), "-i", str(f / "%04d.png"),
                    "-vf", f"{vf},split[a][b];[a]palettegen=max_colors=96:stats_mode=full[p];[b][p]paletteuse=dither=sierra2_4a",
                    "-loop", "0", str(out)], check=True)
    shutil.rmtree(f)

def tile_page(name, theme, size=240, icon=120):
    c = theme
    logo = anims.A[name].get("logo")
    style = f"color:{c['fg']};--oc-icon-accent:#FF4F1A;--oc-logo-calendar:{c['fg']};--oc-logo-cue:#FF4F1A"
    return HEAD + f"""<div style="width:{size}px;height:{size}px;background:{c['bg']};display:grid;place-items:center;{style}">
      {svg(name, icon if not logo else int(size * .62))}</div>""" + "</body></html>"

async def main():
    async with async_playwright() as p:
        b = await p.chromium.launch(**({"executable_path": os.environ["OC_CHROME"]} if os.environ.get("OC_CHROME") else {}), args=["--allow-file-access-from-files"])
        page = await b.new_page(device_scale_factor=1)

        # 1. one GIF per animation (light), plus dark versions of the logo ones
        for n, a in anims.A.items():
            ms = period(n)
            if a["kind"] == "loop" and ms < 1500:
                ms *= 2  # short loops: two cycles so the GIF doesn't feel jittery
            await record(page, annotate(tile_page(n, L)), 240, 240, ms, GIF / f"{n}.gif")
            if a.get("logo"):
                await record(page, annotate(tile_page(n, D, size=320)), 320, 320, ms, GIF / f"{n}-dark.gif")
            print("gif", n, flush=True)

        # 2. showcase: every animation at once
        order = ["logo-intro", "logo-loader", "alarm-ring", "bell-ring", "snooze", "sunrise", "countdown", "mission-shake", "sync",
                 "check-draw", "celebrate", "trash", "sparkles", "tab-today", "tab-calendar", "tab-plan", "tab-alarms", "tab-settings"]
        cells = ""
        for n in order:
            dark = n in ("logo-intro", "alarm-ring", "mission-shake")
            c = D if dark else L
            size = 96 if anims.A[n].get("logo") else 64
            cells += (f'<div style="background:{c["card"]};color:{c["fg"]};border-radius:24px;height:178px;display:flex;flex-direction:column;'
                      f'align-items:center;justify-content:center;gap:16px;--oc-icon-accent:#FF4F1A;--oc-logo-calendar:{c["fg"]};--oc-logo-cue:#FF4F1A">'
                      f'{svg(n, size)}<span style="font-size:13px;color:{c["muted"]}">{n}</span></div>')
        show = HEAD + f"""<div style="width:1240px;padding:44px 40px 40px;background:#F7F5F0">
          <div style="font-family:Outfit;font-weight:600;font-size:34px;color:#16142E">OnCue motion</div>
          <div style="color:#5A5868;margin:6px 0 26px;font-size:16px">18 animated icons · rest state = the static icon · CSS only, respects reduced motion</div>
          <div style="display:grid;grid-template-columns:repeat(6,1fr);gap:14px">{cells}</div></div></body></html>"""
        await record(page, annotate(show), 1240, 760, 6000, GIF / "_showcase.gif", fps=24, scale=0.8)
        print("showcase", flush=True)

        # 3. tab bar in context: selection moves left to right, each icon plays when it becomes active
        tabs = [("tab-today", "Today"), ("tab-calendar", "Calendar"), ("tab-plan", "Plan"), ("tab-alarms", "Alarms"), ("tab-settings", "Settings")]
        step = 1100
        items = "".join(f'<div class="t" data-i="{i}">{svg(n, 26, "tabicon")}<span>{lbl}</span></div>' for i, (n, lbl) in enumerate(tabs))
        tabhtml = HEAD + f"""<style>
          .bar{{position:relative;display:grid;grid-template-columns:repeat(5,1fr);width:420px;height:84px;padding:8px 8px 0;background:#FFFFFF;border-radius:28px;box-shadow:0 1px 2px rgb(22 20 46/.06),0 8px 24px rgb(22 20 46/.08)}}
          .t{{position:relative;z-index:1;display:flex;flex-direction:column;align-items:center;gap:3px;padding-top:9px;color:#98969F;font-size:11px;font-weight:600}}
          .t.on{{color:#C2370F}} .t.on svg{{color:#FF4F1A}}
          .pill{{position:absolute;top:8px;left:8px;width:80.8px;height:58px;border-radius:20px;background:#FFE4D9}}
        </style><div style="width:500px;height:170px;background:#F7F5F0;display:grid;place-items:center">
          <div class="bar"><div class="pill"></div>{items}</div></div>
        <script>
          const W = 80.8, step = {step};
          const ease = x => 1 - Math.pow(1 - x, 3);
          window.frame = (t) => {{
            const k = Math.floor(t / step) % 5, local = t % step;
            const prev = (k + 4) % 5, x = Math.min(1, local / 320);
            const pos = (prev + (k - prev) * ease(x)) * W;
            document.querySelector('.pill').style.transform = `translateX(${{pos}}px) scaleX(${{1 + .18 * Math.sin(Math.PI * x)}})`;
            document.querySelectorAll('.t').forEach((el, i) => el.classList.toggle('on', i === k));
            document.querySelectorAll('.t').forEach((el, i) => {{
              const s = el.querySelector('svg');
              s.getAnimations({{subtree:true}}).forEach(a => {{ a.pause(); a.currentTime = i === k ? local : 99999; }});
            }});
          }};
        </script></body></html>"""
        await record(page, annotate(tabhtml), 500, 170, step * 5, GIF / "_tabbar.gif", setup=True)
        print("tabbar", flush=True)
        await b.close()

asyncio.run(main())

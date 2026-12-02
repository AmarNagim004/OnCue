import os
"""Presentation boards for icon pack v2. python3 -I boards.py <pack-dir>"""
import sys, asyncio, pathlib, json
sys.path.insert(0, str(pathlib.Path(__file__).parent))
import board
PACK = pathlib.Path(sys.argv[1]).resolve()
OUT = PACK / "boards"; OUT.mkdir(exist_ok=True)
sprite = (PACK / "oncue-icons.svg").read_text()
meta = json.loads((PACK / "icons.json").read_text())
G = meta["groups"]
F = board.FONTS

HEAD = f"""<!doctype html><html><head><meta charset="utf-8"><style>
@font-face{{font-family:Inter;src:url(file://{F}/inter-latin-wght-normal.woff2)}}
@font-face{{font-family:Outfit;src:url(file://{F}/outfit-latin-wght-normal.woff2)}}
*{{box-sizing:border-box}} body{{margin:0;font-family:Inter;background:#F7F5F0;color:#16142E}}
h1{{font-family:Outfit;font-weight:600;font-size:46px;margin:0;letter-spacing:-.01em}} .sub{{color:#5A5868;font-size:18px;margin:10px 0 34px}}
h2{{font-family:Outfit;font-weight:600;font-size:22px;margin:34px 0 14px;display:flex;align-items:center;gap:10px}}
h2 small{{font-family:Inter;font-weight:500;font-size:14px;color:#5A5868}}
.g{{display:grid;grid-template-columns:repeat(11,1fr);gap:12px}}
.c{{position:relative;background:#fff;border-radius:18px;height:104px;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:12px}}
.c span{{font-size:11px;color:#5A5868}} .c svg{{width:30px;height:30px}}
.c.new::after{{content:"";position:absolute;top:10px;right:10px;width:7px;height:7px;border-radius:50%;background:#FF4F1A}}
.pill{{display:inline-block;padding:3px 10px;border-radius:99px;background:#FFE4D9;color:#C2370F;font:600 12px Inter}}
</style></head><body>{sprite}"""

def use(n, cls=""):
    return f'<svg class="{cls}"><use href="#oc-{n}"/></svg>'

async def main():
    # ---- 1. full UI pack
    def grid(names, new=False):
        return '<div class="g">' + "".join(f'<div class="c {"new" if new else ""}">{use(n)}<span>{n}</span></div>' for n in names) + "</div>"
    ui = HEAD + f"""<div style="padding:56px 60px 60px;width:1800px">
      <h1>OnCue icon pack <span style="color:#FF4F1A">v2</span></h1>
      <div class="sub">148 icons · 24 px grid · 2 px round stroke · currentColor · every icon in the app is now OnCue's own</div>
      <h2>Brand kit v1 <small>55 · unchanged</small></h2>{grid(G["kit"])}
      <h2>Redrawn in OnCue style <span class="pill">replaces Lucide</span> <small>39 · same names, no call-site changes</small></h2>{grid(G["replaces-lucide"], True)}
      <h2>New <small>15 · Plan, sprints, sharing, offline</small></h2>{grid(G["new"], True)}
      <div style="margin-top:34px;background:#16142E;border-radius:28px;padding:34px 40px;display:flex;justify-content:space-between;color:#F7F5F0">
        {''.join(use(n) .replace('<svg class="">', f'<svg style="width:40px;height:40px;color:{"#FF4F1A" if n in ("plan","sprint","celebrate") else "#F7F5F0"}">') for n in ["plan","project","sprint","burndown","columns","priority","points","routine","carry-over","deadline","flag","target","zap","celebrate","globe","cloud-off"])}
      </div></div></body></html>"""
    await board.shoot(ui, str(OUT / "icon-pack-v2.png"), width=1800)

    # ---- 2. marks
    cols = ["#FF4F1A", "#F5A524", "#7CC63E", "#17B0A2", "#3B9EF0", "#6C6CF6", "#A45CF0", "#EF4F96"]
    inv = {}
    for e, n in meta["emoji"].items():
        inv.setdefault(n, e)
    def tiles(dark):
        surf, txt = ("#16142E", "#F7F5F0") if dark else ("#FFFFFF", "#16142E")
        out = ""
        for i, n in enumerate(G["marks"]):
            out += (f'<div class="t" style="--pc:{cols[i % 8]};--s:{surf};--tx:{txt}"><span class="m">{use(n)}</span>'
                    f'<span class="lab">{n[5:]}</span><span class="em">{inv.get(n, "")}</span></div>')
        return out
    mk = HEAD + f"""<style>
      .tg{{display:grid;grid-template-columns:repeat(13,1fr);gap:12px}}
      .t{{background:var(--s);border-radius:22px;padding:16px 4px 12px;display:flex;flex-direction:column;align-items:center;gap:8px}}
      .m{{--oc-icon-accent:#FF4F1A;display:grid;place-items:center;width:72px;height:72px;border-radius:24px;background:color-mix(in srgb,var(--pc) 20%,var(--s));color:color-mix(in srgb,var(--pc) 70%,var(--tx))}}
      .m svg{{width:42px;height:42px}} .lab{{font-size:11px;color:color-mix(in srgb,var(--tx) 60%,transparent)}} .em{{font-size:15px;line-height:1}}
      .dark{{background:#0E0C20;border-radius:30px;padding:26px;margin-top:22px}}
    </style><div style="padding:56px 60px 60px;width:1800px">
      <h1>Marks for projects &amp; routines</h1>
      <div class="sub">39 duotone marks replace the emoji in Plan. Body in the project colour, one detail in Cue Orange, like the logo's cue layer.
      The emoji stays what's stored, so nothing needs migrating.</div>
      <div class="tg">{tiles(False)}</div><div class="dark"><div class="tg">{tiles(True)}</div></div></div></body></html>"""
    await board.shoot(mk, str(OUT / "marks.png"), width=1800)

    # ---- 3. Plan before / after
    projects = [("Software construction", "📚", "mark-books", "#6C6CF6", "4 tasks · due Fri"), ("Internship", "💼", "mark-work", "#F5A524", "2 tasks"),
                ("Lab report", "🧪", "mark-lab", "#7CC63E", "Due tomorrow"), ("Portfolio site", "💻", "mark-laptop", "#17B0A2", "Sprint 3 · 18 pts"),
                ("Thesis", "🎓", "mark-grad", "#A45CF0", "12 days left"), ("Side project", "🚀", "mark-rocket", "#EF4F96", "Backlog · 9")]
    routines = [("Morning", "☀️", "mark-sun", "#F5A524"), ("School bag", "🎒", "mark-backpack", "#3B9EF0"), ("Gym", "🏃", "mark-run", "#7CC63E"), ("Wind down", "🌙", "mark-moon", "#6C6CF6")]
    def phone(after):
        pt = "".join(f'''<div class="pt" style="--pc:{c}"><span class="pm">{use(m) if after else f'<b class="emo">{e}</b>'}</span>
            <div><div class="pn">{n}</div><div class="ps">{s}</div></div><div class="bar"><i style="width:{30 + i * 11}%"></i></div></div>'''
            for i, (n, e, m, c, s) in enumerate(projects))
        rt = "".join(f'<div class="rt" style="--pc:{c}"><span class="rm">{use(m) if after else f"<b class=emo>{e}</b>"}</span>{n}</div>' for n, e, m, c in routines)
        starters = "".join(f'''<div class="st" style="--pc:{c}"><span class="sm">{use(m) if after else f'<b class="emo">{e}</b>'}</span><div><b>{t}</b><span>{s}</span></div></div>'''
            for e, m, c, t, s in [("📚", "mark-books", "#6C6CF6", "Start a project", "Group tasks for a course or job"),
                                  ("📝", "mark-note", "#F5A524", "Write a note", "Checklists become steps"),
                                  ("🎒", "mark-backpack", "#17B0A2", "Make a routine", "Things to do every school day")])
        return f'''<div class="ph"><div class="hd"><span style="display:flex;align-items:center;gap:8px">{use("plan" if after else "list-checks", "hi")} Plan</span><small>{"After · OnCue marks" if after else "Before · emoji"}</small></div>
          <div class="sec">Projects</div><div class="pg">{pt}</div>
          <div class="sec">Routines</div><div class="rg">{rt}</div>
          <div class="sec">Empty-state starters</div><div class="sg">{starters}</div></div>'''
    pa = HEAD + f"""<style>
      .wrap{{display:flex;gap:44px;justify-content:center}}
      .ph{{width:430px;background:#F7F5F0;border:10px solid #16142E;border-radius:56px;padding:34px 20px 26px;box-shadow:0 30px 60px rgb(22 20 46/.18)}}
      .hd{{display:flex;justify-content:space-between;align-items:center;font:600 30px Outfit;margin-bottom:6px}} .hd small{{font:500 12px Inter;color:#5A5868}}
      .hi{{width:28px;height:28px;color:#FF4F1A}}
      .sec{{font:600 12px Inter;letter-spacing:.06em;text-transform:uppercase;color:#5A5868;margin:18px 4px 10px}}
      .pg{{display:grid;grid-template-columns:1fr 1fr;gap:10px}}
      .pt{{background:#fff;border-radius:20px;padding:14px;display:flex;flex-direction:column;gap:10px}}
      .pm,.rm,.sm{{--oc-icon-accent:#FF4F1A;display:grid;place-items:center;width:40px;height:40px;border-radius:13px;background:color-mix(in srgb,var(--pc) 20%,#fff);color:color-mix(in srgb,var(--pc) 70%,#16142E)}}
      .pm svg,.sm svg{{width:24px;height:24px}} .rm svg{{width:19px;height:19px}}
      .emo{{font-size:21px;line-height:1}} .rm .emo{{font-size:16px}}
      .pn{{font:600 14px Inter}} .ps{{font-size:12px;color:#5A5868;margin-top:2px}}
      .bar{{height:5px;border-radius:9px;background:color-mix(in srgb,var(--pc) 18%,#fff)}} .bar i{{display:block;height:100%;border-radius:9px;background:var(--pc)}}
      .rg{{display:grid;grid-template-columns:1fr 1fr;gap:8px}}
      .rt{{display:flex;align-items:center;gap:10px;background:#fff;border-radius:16px;padding:9px;font:600 13px Inter}} .rt .rm{{width:32px;height:32px;border-radius:10px}}
      .sg{{display:flex;flex-direction:column;gap:8px}}
      .st{{display:flex;gap:12px;align-items:center;padding:12px;border-radius:20px;background:color-mix(in srgb,var(--pc) 12%,#fff)}}
      .st .sm{{width:48px;height:48px;border-radius:16px;background:#fff;box-shadow:0 1px 2px rgb(22 20 46/.08)}} .st .sm svg{{width:28px;height:28px}} .st .emo{{font-size:24px}}
      .st b{{display:block;font:600 14px Inter}} .st span:not(.sm){{font-size:12px;color:#5A5868}}
    </style><div style="padding:56px 60px 70px;width:1100px"><h1>Plan: emoji → OnCue marks</h1>
      <div class="sub">Same data, same layout. Marks pick up each project's colour and carry the Cue Orange detail.</div>
      <div class="wrap">{phone(False)}{phone(True)}</div></div></body></html>"""
    await board.shoot(pa, str(OUT / "plan-before-after.png"), width=1100)

asyncio.run(main())

"""Writes preview.html: a self-contained page with every icon and every animation (click to replay)."""
import sys, pathlib, json
sys.path.insert(0, str(pathlib.Path(__file__).parent))
import anims
PACK = pathlib.Path(sys.argv[1]).resolve()
sprite = (PACK / "oncue-icons.svg").read_text()
css = (PACK / "motion/oncue-motion.css").read_text()
meta = json.loads((PACK / "icons.json").read_text())
G = meta["groups"]
def cells(names):
    return "".join(f'<button class="c" title="oc-{n}" onclick="navigator.clipboard&&navigator.clipboard.writeText(\'{n}\')"><svg><use href="#oc-{n}"/></svg><span>{n}</span></button>' for n in names)
anim = ""
for n, a in anims.A.items():
    vb = "0 0 256 256" if a.get("logo") else "0 0 24 24"
    stroke = "" if a.get("logo") else 'fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"'
    state = "is-looping" if a["kind"] == "loop" else "is-playing"
    anim += (f'<button class="c a" data-kind="{a["kind"]}" onclick="replay(this)"><svg class="oc-anim {state}" viewBox="{vb}" {stroke}>{a["markup"]}</svg>'
             f'<span>{n}</span><em>{a["kind"]} · {a["dur"]} ms</em><small>{a["use"]}</small></button>')
html = f"""<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>OnCue icon pack v2 · preview</title><style>
:root{{--bg:#F7F5F0;--card:#fff;--fg:#16142E;--muted:#5A5868;--oc-icon-accent:#FF4F1A;--oc-logo-calendar:var(--fg);--oc-logo-cue:#FF4F1A;color-scheme:light}}
.dark{{--bg:#0E0C20;--card:#16142E;--fg:#F7F5F0;--muted:#98969F}}
body{{margin:0;background:var(--bg);color:var(--fg);font:14px/1.4 Inter,system-ui,sans-serif;padding:40px}}
h1{{font:600 36px Outfit,system-ui;margin:0}} h2{{font:600 20px Outfit,system-ui;margin:36px 0 12px}} p{{color:var(--muted)}}
.bar{{display:flex;gap:10px;align-items:center;margin:18px 0}} .bar button{{border:0;border-radius:99px;padding:8px 14px;background:var(--card);color:var(--fg);font:600 13px Inter,system-ui;cursor:pointer}}
.g{{display:grid;grid-template-columns:repeat(auto-fill,minmax(120px,1fr));gap:10px}}
.c{{all:unset;cursor:pointer;background:var(--card);border-radius:16px;padding:16px 6px 12px;display:flex;flex-direction:column;align-items:center;gap:10px;color:var(--fg)}}
.c svg{{width:var(--s,28px);height:var(--s,28px)}} .c span{{font-size:11px;color:var(--muted)}}
.c.a{{gap:6px;padding:22px 10px 14px;text-align:center}} .c.a svg{{width:64px;height:64px;margin-bottom:8px}} .c.a em{{font-size:11px;color:#FF4F1A;font-style:normal}} .c.a small{{font-size:11px;color:var(--muted)}}
.ga{{display:grid;grid-template-columns:repeat(auto-fill,minmax(200px,1fr));gap:12px}}
.marks .c svg{{padding:12px;width:60px;height:60px;border-radius:20px;background:color-mix(in srgb,var(--pc) 20%,var(--card));color:color-mix(in srgb,var(--pc) 70%,var(--fg))}}
{css}
</style></head><body>{sprite}
<h1>OnCue icon pack v2</h1><p>Click an icon to copy its name. Click an animation to replay it. Everything here is the exact markup and CSS the app uses.</p>
<div class="bar"><button onclick="document.documentElement.classList.toggle('dark')">Light / dark</button>
<button onclick="document.querySelectorAll('.g:not(.ga)').forEach(g=>g.style.setProperty('--s',g.style.getPropertyValue('--s')==='16px'?'28px':'16px'))">16 px / 28 px</button>
<button onclick="document.documentElement.style.setProperty('--oc-icon-accent',getComputedStyle(document.documentElement).getPropertyValue('--oc-icon-accent').trim()==='currentColor'?'#FF4F1A':'currentColor')">Accent on / off</button></div>
<h2>Motion · {len(anims.A)}</h2><div class="ga">{anim}</div>
<h2>Marks · {len(G['marks'])}</h2><div class="g marks">{"".join(f'<button class="c" style="--pc:{["#FF4F1A","#F5A524","#7CC63E","#17B0A2","#3B9EF0","#6C6CF6","#A45CF0","#EF4F96"][i%8]}" onclick="navigator.clipboard&&navigator.clipboard.writeText(\'{n}\')"><svg><use href="#oc-{n}"/></svg><span>{n}</span></button>' for i,n in enumerate(G['marks']))}</div>
<h2>Redrawn (replaces Lucide) · {len(G['replaces-lucide'])}</h2><div class="g">{cells(G['replaces-lucide'])}</div>
<h2>New · {len(G['new'])}</h2><div class="g">{cells(G['new'])}</div>
<h2>Brand kit v1 · {len(G['kit'])}</h2><div class="g">{cells(G['kit'])}</div>
<script>
function replay(b){{const s=b.querySelector('svg');if(b.dataset.kind==='loop'){{s.classList.toggle('is-looping');return}}s.classList.remove('is-playing');void s.getBoundingClientRect();s.classList.add('is-playing')}}
setInterval(()=>document.querySelectorAll('.c.a[data-kind=once]').forEach(replay),3200);
</script></body></html>"""
(PACK / "preview.html").write_text(html)
print(len(html))

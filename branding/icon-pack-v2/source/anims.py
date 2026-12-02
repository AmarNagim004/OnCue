# OnCue motion pack: animated icons. Each entry: inner markup (part classes "oca-*"), CSS for those parts,
# kind ("loop" = runs while .is-looping, "once" = plays when triggered), duration (ms) and, for GIF/preview
# of one-shot animations, the pause before it repeats.
#
# Rest state = the static icon. Nothing moves unless a trigger is on, and prefers-reduced-motion switches it all off.

STROKE_ROOT = 'viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"'
LOGO_ROOT = 'viewBox="0 0 256 256"'
DOT = 'fill="currentColor" stroke="none"'
ACC = 'style="stroke:var(--oc-icon-accent,currentColor)"'
ACCF = 'style="fill:var(--oc-icon-accent,currentColor)" stroke="none"'

# "PLAY" is replaced with the trigger selector (see build: playing, looping, or inside an active tab/nav link).
OUT = "var(--oca-out,cubic-bezier(.22,1,.36,1))"
BOUNCE = "var(--oca-bounce,cubic-bezier(.34,1.45,.64,1))"
INOUT = "var(--oca-inout,cubic-bezier(.65,0,.35,1))"
IT = "var(--oca-iter,1)"

A = {}

# ---------------------------------------------------------------- alarm ringing
A["alarm-ring"] = dict(kind="loop", dur=1400, root=STROKE_ROOT, use="ringing screen, alarm cards while ringing, 'Wake-up alarms set'", markup=
    '<g class="oca-ar-body"><circle cx="12" cy="13.5" r="7"/><path d="M7.3 19.3 5.8 21M16.7 19.3l1.5 1.7"/><path d="M12 10.5v3l2.5 2.5"/></g>'
    '<path class="oca-ar-bl" d="M3.2 7.3a3.4 3.4 0 0 1 4-4"/><path class="oca-ar-br" d="M20.8 7.3a3.4 3.4 0 0 0-4-4"/>'
    f'<path class="oca-ar-wl" d="M1.6 11a7.6 7.6 0 0 0 0 5" {ACC}/><path class="oca-ar-wr" d="M22.4 11a7.6 7.6 0 0 1 0 5" {ACC}/>',
    css=f"""
.oca-ar-body{{transform-origin:12px 13.5px}} .oca-ar-bl{{transform-origin:5.2px 5.3px}} .oca-ar-br{{transform-origin:18.8px 5.3px}}
.oca-ar-wl,.oca-ar-wr{{opacity:0}} .oca-ar-wl{{transform-origin:3px 13.5px}} .oca-ar-wr{{transform-origin:21px 13.5px}}
PLAY .oca-ar-body{{animation:oca-ar-shake 1.4s linear {IT} both}}
PLAY .oca-ar-bl{{animation:oca-ar-bell-l 1.4s linear {IT} both}}
PLAY .oca-ar-br{{animation:oca-ar-bell-r 1.4s linear {IT} both}}
PLAY .oca-ar-wl,PLAY .oca-ar-wr{{animation:oca-ar-wave 1.4s {OUT} {IT} both}}
@keyframes oca-ar-shake{{0%,46%,100%{{transform:none}}4%{{transform:rotate(-11deg)}}8%{{transform:rotate(11deg)}}12%{{transform:rotate(-11deg)}}16%{{transform:rotate(11deg)}}20%{{transform:rotate(-10deg)}}24%{{transform:rotate(9deg)}}28%{{transform:rotate(-7deg)}}32%{{transform:rotate(5deg)}}36%{{transform:rotate(-3deg)}}40%{{transform:rotate(1.5deg)}}}}
@keyframes oca-ar-bell-l{{0%,46%,100%{{transform:none}}4%,12%,20%,28%{{transform:translate(-.6px,-1.2px) rotate(-14deg)}}8%,16%,24%,32%{{transform:translate(.3px,.4px) rotate(6deg)}}}}
@keyframes oca-ar-bell-r{{0%,46%,100%{{transform:none}}4%,12%,20%,28%{{transform:translate(-.3px,.4px) rotate(-6deg)}}8%,16%,24%,32%{{transform:translate(.6px,-1.2px) rotate(14deg)}}}}
@keyframes oca-ar-wave{{0%{{opacity:0;transform:scale(.6)}}10%{{opacity:1}}40%{{opacity:0;transform:scale(1.25)}}100%{{opacity:0}}}}
""")

# ---------------------------------------------------------------- bell (reminder) ringing
A["bell-ring"] = dict(kind="loop", dur=1600, root=STROKE_ROOT, use="reminder toggled on, lock-screen style reminder cards", markup=
    '<path class="oca-br-body" d="M18 16.5V11a6 6 0 0 0-12 0v5.5L4.5 18.5h15Z"/><path class="oca-br-clap" d="M10 21.5h4"/>'
    f'<path class="oca-br-wl" d="M2.8 9a9 9 0 0 1 2.4-5.2" {ACC}/><path class="oca-br-wr" d="M21.2 9a9 9 0 0 0-2.4-5.2" {ACC}/>',
    css=f"""
.oca-br-body{{transform-origin:12px 3.5px}} .oca-br-clap{{transform-origin:12px 3.5px}} .oca-br-wl{{transform-origin:6px 8px}} .oca-br-wr{{transform-origin:18px 8px}}
PLAY .oca-br-body{{animation:oca-br-swing 1.6s {INOUT} {IT} both}}
PLAY .oca-br-clap{{animation:oca-br-clap 1.6s {INOUT} {IT} both}}
PLAY .oca-br-wl,PLAY .oca-br-wr{{animation:oca-br-wave 1.6s {OUT} {IT} both}}
@keyframes oca-br-swing{{0%,60%,100%{{transform:none}}8%{{transform:rotate(16deg)}}20%{{transform:rotate(-13deg)}}32%{{transform:rotate(9deg)}}44%{{transform:rotate(-5deg)}}54%{{transform:rotate(2deg)}}}}
@keyframes oca-br-clap{{0%,64%,100%{{transform:none}}12%{{transform:rotate(-12deg)}}24%{{transform:rotate(13deg)}}36%{{transform:rotate(-9deg)}}48%{{transform:rotate(5deg)}}58%{{transform:rotate(-2deg)}}}}
@keyframes oca-br-wave{{0%,100%{{opacity:1;transform:none}}6%{{opacity:0;transform:scale(.7)}}22%{{opacity:1;transform:scale(1.12)}}40%{{transform:none}}}}
""")

# ---------------------------------------------------------------- snooze
A["snooze"] = dict(kind="loop", dur=2400, root=STROKE_ROOT, use="snoozed alarm, snooze button while counting down", markup=
    '<path class="oca-sz-big" d="M3.5 11.5h7l-7 9h7"/><path class="oca-sz-small" d="M14 4h6l-6 7h6"/>',
    css=f"""
.oca-sz-big{{transform-origin:7px 16px}} .oca-sz-small{{transform-origin:17px 7.5px}}
PLAY .oca-sz-big{{animation:oca-sz-breathe 2.4s {INOUT} {IT} both}}
PLAY .oca-sz-small{{animation:oca-sz-float 2.4s {OUT} {IT} both}}
@keyframes oca-sz-breathe{{0%,100%{{transform:none}}50%{{transform:scale(.92) rotate(-3deg)}}}}
@keyframes oca-sz-float{{0%,100%{{opacity:1;transform:none}}26%{{opacity:0;transform:translate(2px,-3.5px) scale(.9)}}27%{{opacity:0;transform:translate(-6px,7px) scale(.45)}}40%{{opacity:1}}62%{{opacity:1;transform:none}}}}
""")

# ---------------------------------------------------------------- sync
A["sync"] = dict(kind="loop", dur=1100, root=STROKE_ROOT, use="calendar syncing, account sync, pull-to-refresh while refreshing", markup=
    '<g class="oca-sy"><path d="M19.5 9.5A8 8 0 0 0 5 7.5M5 3.5v4h4M4.5 14.5A8 8 0 0 0 19 16.5M19 20.5v-4h-4"/></g>',
    css=f"""
.oca-sy{{transform-origin:12px 12px}}
PLAY .oca-sy{{animation:oca-sy-spin 1.1s {INOUT} {IT} both}}
@keyframes oca-sy-spin{{from{{transform:none}}to{{transform:rotate(360deg)}}}}
""")

# ---------------------------------------------------------------- success check
A["check-draw"] = dict(kind="once", dur=750, hold=1100, root=STROKE_ROOT, use="saved, imported, signed in, sprint closed (toasts and sheets)", markup=
    '<g class="oca-ck"><circle class="oca-ck-ring" cx="12" cy="12" r="9" pathLength="1"/>'
    f'<path class="oca-ck-tick" d="M7.8 12.4l2.9 2.9 5.6-5.8" pathLength="1" {ACC}/></g>',
    css=f"""
.oca-ck{{transform-origin:12px 12px}} .oca-ck-ring{{transform-origin:12px 12px;transform:rotate(-90deg)}}
PLAY .oca-ck-ring{{stroke-dasharray:1;animation:oca-ck-draw .42s {OUT} both}}
PLAY .oca-ck-tick{{stroke-dasharray:1;animation:oca-ck-draw .32s .3s {OUT} both}}
PLAY .oca-ck{{animation:oca-ck-pop .3s .55s {BOUNCE} both}}
@keyframes oca-ck-draw{{0%{{stroke-dashoffset:1;opacity:0}}1%{{opacity:1}}100%{{stroke-dashoffset:0;opacity:1}}}}
@keyframes oca-ck-pop{{0%,100%{{transform:none}}50%{{transform:scale(1.12)}}}}
""")

# ---------------------------------------------------------------- sunrise (wake-up rules)
A["sunrise"] = dict(kind="loop", dur=2800, root=STROKE_ROOT, use="wake-up rules, 'Tomorrow · first class' card", markup=
    '<path d="M3 19h18"/><path class="oca-sr-sun" d="M7 19a5 5 0 0 1 10 0"/>'
    f'<g class="oca-sr-up" {ACC}><path d="M12 4v5M9.5 6.5 12 4l2.5 2.5"/></g>'
    '<path class="oca-sr-r1" d="M4.6 11.6l1.4 1.4"/><path class="oca-sr-r2" d="M19.4 11.6 18 13"/>',
    css=f"""
.oca-sr-sun{{transform-origin:12px 19px}} .oca-sr-r1{{transform-origin:5.3px 12.3px}} .oca-sr-r2{{transform-origin:18.7px 12.3px}}
PLAY .oca-sr-sun{{animation:oca-sr-rise 2.8s {OUT} {IT} both}}
PLAY .oca-sr-up{{animation:oca-sr-arrow 2.8s {OUT} {IT} both}}
PLAY .oca-sr-r1,PLAY .oca-sr-r2{{animation:oca-sr-ray 2.8s {BOUNCE} {IT} both}}
@keyframes oca-sr-rise{{0%,100%{{transform:none}}10%{{transform:scaleY(0)}}40%{{transform:none}}}}
@keyframes oca-sr-arrow{{0%,100%{{opacity:1;transform:none}}8%{{opacity:0;transform:translateY(5px)}}22%{{opacity:0;transform:translateY(5px)}}48%{{opacity:1;transform:none}}}}
@keyframes oca-sr-ray{{0%,100%{{opacity:1;transform:none}}8%,32%{{opacity:0;transform:scale(0)}}50%{{opacity:1;transform:none}}}}
""")

# ---------------------------------------------------------------- countdown (next up)
A["countdown"] = dict(kind="loop", dur=3000, root=STROKE_ROOT, use="'Next up · in 12 min', countdown chips, quick alarms", markup=
    '<circle cx="12" cy="13.5" r="7.5"/><path class="oca-cd-btn" d="M10 2.5h4"/><path d="M18.3 7.2l1.7-1.7"/>'
    f'<path class="oca-cd-hand" d="M12 9.5v4" {ACC}/>' + f'<circle cx="12" cy="13.5" r="1" {DOT}/>',
    css=f"""
.oca-cd-hand{{transform-origin:12px 13.5px}}
PLAY .oca-cd-hand{{animation:oca-cd-sweep 3s linear {IT} both}}
PLAY .oca-cd-btn{{animation:oca-cd-press 3s {OUT} {IT} both}}
@keyframes oca-cd-sweep{{to{{transform:rotate(360deg)}}}}
@keyframes oca-cd-press{{0%,10%,100%{{transform:none}}4%{{transform:translateY(1.3px)}}}}
""")

# ---------------------------------------------------------------- shake mission
A["mission-shake"] = dict(kind="loop", dur=1200, root=STROKE_ROOT, use="shake mission screen and picker", markup=
    '<g class="oca-ms"><rect x="7.5" y="3" width="9" height="18" rx="2.5"/><path d="M11 18h2"/></g>'
    f'<path class="oca-ms-wl" d="M4 8.5a8 8 0 0 0 0 7" {ACC}/><path class="oca-ms-wr" d="M20 8.5a8 8 0 0 1 0 7" {ACC}/>',
    css=f"""
.oca-ms{{transform-origin:12px 12px}} .oca-ms-wl{{transform-origin:7px 12px}} .oca-ms-wr{{transform-origin:17px 12px}}
PLAY .oca-ms{{animation:oca-ms-shake 1.2s linear {IT} both}}
PLAY .oca-ms-wl,PLAY .oca-ms-wr{{animation:oca-ms-wave 1.2s {OUT} {IT} both}}
@keyframes oca-ms-shake{{0%,52%,100%{{transform:none}}6%{{transform:rotate(-14deg) translateX(-1px)}}14%{{transform:rotate(14deg) translateX(1px)}}22%{{transform:rotate(-12deg) translateX(-1px)}}30%{{transform:rotate(12deg) translateX(1px)}}38%{{transform:rotate(-6deg)}}46%{{transform:rotate(3deg)}}}}
@keyframes oca-ms-wave{{0%,100%{{opacity:1;transform:none}}6%{{opacity:0;transform:scale(.6)}}30%{{opacity:1;transform:scale(1.15)}}52%{{transform:none}}}}
""")

# ---------------------------------------------------------------- sparkles
A["sparkles"] = dict(kind="loop", dur=2200, root=STROKE_ROOT, use="suggestions, empty Plan welcome, 'new' badges", markup=
    '<path class="oca-sp-big" d="M10 3.5c.6 3.9 2.6 5.9 6.5 6.5-3.9.6-5.9 2.6-6.5 6.5-.6-3.9-2.6-5.9-6.5-6.5 3.9-.6 5.9-2.6 6.5-6.5Z"/>'
    f'<path class="oca-sp-small" d="M18 14.5c.3 1.6 1.2 2.5 2.8 2.8-1.6.3-2.5 1.2-2.8 2.8-.3-1.6-1.2-2.5-2.8-2.8 1.6-.3 2.5-1.2 2.8-2.8Z" {ACC}/>'
    f'<circle class="oca-sp-dot" cx="18.8" cy="5.2" r="1.15" {ACCF}/>',
    css=f"""
.oca-sp-big{{transform-origin:10px 10px}} .oca-sp-small{{transform-origin:18px 17.3px}} .oca-sp-dot{{transform-origin:18.8px 5.2px}}
PLAY .oca-sp-big{{animation:oca-sp-big 2.2s {INOUT} {IT} both}}
PLAY .oca-sp-small{{animation:oca-sp-tw 2.2s {INOUT} {IT} both}}
PLAY .oca-sp-dot{{animation:oca-sp-tw 2.2s -.9s {INOUT} {IT} both}}
@keyframes oca-sp-big{{0%,100%{{transform:none}}50%{{transform:scale(.86) rotate(12deg)}}}}
@keyframes oca-sp-tw{{0%,100%{{opacity:1;transform:none}}35%{{opacity:.15;transform:scale(.3) rotate(-45deg)}}65%{{opacity:1;transform:scale(1.25)}}}}
""")

# ---------------------------------------------------------------- celebrate (project / sprint done)
_conf = [  # (markup, final cx, cy) - pieces fly out of the cone's mouth (≈12.5,11.5)
    ('<path d="M14 3.5c.6 1.4-.8 2.4-.2 3.8"/>', 14, 5.4),
    ('<path d="M20.5 10c-1.4-.6-2.4.8-3.8.2"/>', 18.6, 10),
    ('<path d="M16 8l3-3"/>', 17.5, 6.5),
    (f'<circle cx="10.5" cy="4.2" r="1.15" {DOT}/>', 10.5, 4.2),
    (f'<circle cx="19.8" cy="14.5" r="1.15" {DOT}/>', 19.8, 14.5),
    (f'<circle cx="19.5" cy="3.8" r=".9" {DOT}/>', 19.5, 3.8),
]
_extra = [  # day-cell confetti in the accent colour; only visible while it plays
    (7.2, 2.2, 25), (21.2, 7.2, -20), (22, 18.5, 40), (15.2, 1.4, -35), (12.5, 2.5, 15)]
_cm = ""
for i, (mk, x, y) in enumerate(_conf):
    _cm += f'<g class="oca-cb-p" style="--dx:{12.5 - x:.1f}px;--dy:{11.5 - y:.1f}px;--d:{i * 25}ms">{mk}</g>'
for i, (x, y, r) in enumerate(_extra):
    _cm += (f'<rect class="oca-cb-x" x="{x - 1.1:.1f}" y="{y - 1.1:.1f}" width="2.2" height="2.2" rx=".6" stroke="none" '
            f'style="fill:var(--oc-icon-accent,currentColor);--dx:{12.5 - x:.1f}px;--dy:{11.5 - y:.1f}px;--r:{r}deg;--d:{60 + i * 30}ms"/>')
A["celebrate"] = dict(kind="once", dur=1100, hold=900, root=STROKE_ROOT, use="project finished, sprint closed, last task of the day ticked", markup=
    '<g class="oca-cb-cone"><path d="M4.2 20.6a.6.6 0 0 1-.8-.8l4.4-11 7.4 7.4Z"/><path d="M9.5 13.5l1.5 1.5"/></g>' + _cm,
    css=f"""
.oca-cb-cone{{transform-origin:5px 19px}} .oca-cb-x{{opacity:0}}
PLAY .oca-cb-cone{{animation:oca-cb-cone .5s {BOUNCE} both}}
PLAY .oca-cb-p{{animation:oca-cb-fly .6s calc(.12s + var(--d)) {BOUNCE} both}}
PLAY .oca-cb-x{{animation:oca-cb-burst .9s calc(.12s + var(--d)) {OUT} both}}
@keyframes oca-cb-cone{{0%{{transform:rotate(-16deg) scale(.85)}}45%{{transform:rotate(8deg) scale(1.06)}}100%{{transform:none}}}}
@keyframes oca-cb-fly{{0%{{opacity:0;transform:translate(var(--dx),var(--dy)) scale(.2)}}30%{{opacity:1}}100%{{opacity:1;transform:none}}}}
@keyframes oca-cb-burst{{0%{{opacity:0;transform:translate(var(--dx),var(--dy)) scale(.3)}}20%{{opacity:1}}70%{{opacity:1;transform:rotate(var(--r))}}100%{{opacity:0;transform:translate(0,2.5px) rotate(calc(var(--r) * 2)) scale(.6)}}}}
""")

# ---------------------------------------------------------------- trash
A["trash"] = dict(kind="once", dur=800, hold=900, root=STROKE_ROOT, use="swipe-to-delete, delete buttons (play on press)", markup=
    '<g class="oca-tr-lid"><path d="M4 6.5h16M9.5 6.5v-2A1.5 1.5 0 0 1 11 3h2a1.5 1.5 0 0 1 1.5 1.5v2"/></g>'
    '<g class="oca-tr-can"><path d="M6 6.5l1 13a2 2 0 0 0 2 1.9h6a2 2 0 0 0 2-1.9l1-13M10 11v6M14 11v6"/></g>',
    css=f"""
.oca-tr-lid{{transform-origin:4px 6.5px}} .oca-tr-can{{transform-origin:12px 21.4px}}
PLAY .oca-tr-lid{{animation:oca-tr-lid .8s {BOUNCE} both}}
PLAY .oca-tr-can{{animation:oca-tr-can .8s {OUT} both}}
@keyframes oca-tr-lid{{0%,100%{{transform:none}}35%,55%{{transform:translateY(-2.2px) rotate(-16deg)}}80%{{transform:translateY(.4px)}}}}
@keyframes oca-tr-can{{0%,60%,100%{{transform:none}}75%{{transform:scale(1.05,.92)}}88%{{transform:scale(.98,1.03)}}}}
""")

# ---------------------------------------------------------------- tab bar: plays once when the tab becomes active
CAL = '<rect x="3" y="4.5" width="18" height="16.5" rx="4"/><path d="M3 9.5h18"/>'
A["tab-today"] = dict(kind="once", dur=600, hold=900, root=STROKE_ROOT, tab=True, use="Today tab (replaces icon 'today')", markup=
    f'<g class="oca-tt-page">{CAL}<path class="oca-tt-rings" d="M8 2.5v4M16 2.5v4"/></g>'
    f'<circle class="oca-tt-dot" cx="12" cy="15" r="2.4" {DOT}/>',
    css=f"""
.oca-tt-page{{transform-origin:12px 21px}} .oca-tt-dot{{transform-origin:12px 15px}}
PLAY .oca-tt-page{{animation:oca-tab-squash .5s {BOUNCE} both}}
PLAY .oca-tt-rings{{animation:oca-tab-hop .45s .05s {BOUNCE} both}}
PLAY .oca-tt-dot{{animation:oca-tab-pop .5s .12s {BOUNCE} both}}
""")
A["tab-calendar"] = dict(kind="once", dur=650, hold=900, root=STROKE_ROOT, tab=True, use="Calendar tab (replaces icon 'calendar')", markup=
    f'<g class="oca-tc-page">{CAL}<path class="oca-tc-rings" d="M8 2.5v4M16 2.5v4"/>'
    + "".join(f'<rect class="oca-tc-c" x="{x}" y="{y}" width="2.5" height="2.5" rx=".7" {DOT} style="--d:{i * 45}ms"/>'
              for i, (x, y) in enumerate([(6.75, 12.25), (10.75, 12.25), (14.75, 12.25), (6.75, 15.75), (10.75, 15.75)]))
    + '</g>',
    css=f"""
.oca-tc-page{{transform-origin:12px 21px}} .oca-tc-c{{opacity:0;transform-box:fill-box;transform-origin:center}}
PLAY .oca-tc-page{{animation:oca-tab-squash .5s {BOUNCE} both}}
PLAY .oca-tc-rings{{animation:oca-tab-hop .45s .05s {BOUNCE} both}}
PLAY .oca-tc-c{{animation:oca-tc-cell .62s calc(.08s + var(--d)) {OUT} both}}
@keyframes oca-tc-cell{{0%{{opacity:0;transform:scale(0)}}35%{{opacity:1;transform:scale(1.15)}}70%{{opacity:1;transform:none}}100%{{opacity:0;transform:scale(.6)}}}}
""")
A["tab-plan"] = dict(kind="once", dur=650, hold=900, root=STROKE_ROOT, tab=True, use="Plan tab (new icon 'plan', replaces 'list-checks')", markup=
    '<g class="oca-tp-board"><path d="M15.5 4.5h1a3 3 0 0 1 3 3V18a3 3 0 0 1-3 3h-9a3 3 0 0 1-3-3V7.5a3 3 0 0 1 3-3h1"/>'
    '<rect class="oca-tp-clip" x="8.5" y="2.5" width="7" height="4" rx="1.5"/></g>'
    '<path class="oca-tp-tick" d="M8.5 12.25l2.1 2.1 4.4-4.4" pathLength="1"/><path class="oca-tp-line" d="M9 17.5h6"/>',
    css=f"""
.oca-tp-board{{transform-origin:12px 21px}} .oca-tp-line{{transform-origin:9px 17.5px}}
PLAY .oca-tp-board{{animation:oca-tab-squash .5s {BOUNCE} both}}
PLAY .oca-tp-clip{{animation:oca-tab-hop .45s .05s {BOUNCE} both}}
PLAY .oca-tp-tick{{stroke-dasharray:1;animation:oca-ck-draw .34s .14s {OUT} both}}
PLAY .oca-tp-line{{animation:oca-tp-line .4s .3s {OUT} both}}
@keyframes oca-tp-line{{from{{transform:scaleX(0)}}to{{transform:none}}}}
""")
A["tab-alarms"] = dict(kind="once", dur=700, hold=900, root=STROKE_ROOT, tab=True, use="Alarms tab (replaces icon 'alarm')", markup=
    '<g class="oca-ta-body"><circle cx="12" cy="13.5" r="7"/><path d="M7.3 19.3 5.8 21M16.7 19.3l1.5 1.7"/>'
    '<path class="oca-ta-hand" d="M12 10.5v3"/><path class="oca-ta-min" d="M12 13.5l2.5 2.5"/></g>'
    '<path class="oca-ar-bl" d="M3.2 7.3a3.4 3.4 0 0 1 4-4"/><path class="oca-ar-br" d="M20.8 7.3a3.4 3.4 0 0 0-4-4"/>',
    css=f"""
.oca-ta-body{{transform-origin:12px 13.5px}} .oca-ta-hand,.oca-ta-min{{transform-origin:12px 13.5px}}
PLAY .oca-ta-body{{animation:oca-ta-wiggle .55s linear both}}
PLAY .oca-ta-min{{animation:oca-ta-spin .7s {OUT} both}}
PLAY .oca-ta-body ~ .oca-ar-bl{{animation:oca-ar-bell-l 1.4s linear both}}
PLAY .oca-ta-body ~ .oca-ar-br{{animation:oca-ar-bell-r 1.4s linear both}}
@keyframes oca-ta-wiggle{{0%,100%{{transform:none}}12%{{transform:rotate(-12deg)}}30%{{transform:rotate(11deg)}}48%{{transform:rotate(-8deg)}}66%{{transform:rotate(5deg)}}84%{{transform:rotate(-2deg)}}}}
@keyframes oca-ta-spin{{from{{transform:rotate(-360deg)}}to{{transform:none}}}}
""")
A["tab-settings"] = dict(kind="once", dur=650, hold=900, root=STROKE_ROOT, tab=True, use="Settings tab (replaces icon 'settings')", markup=
    '<path d="M4 7h9M17 7h3M4 17h3M11 17h9"/><circle class="oca-ts-k1" cx="15" cy="7" r="2"/><circle class="oca-ts-k2" cx="9" cy="17" r="2"/>',
    css=f"""
.oca-ts-k1{{transform-origin:15px 7px}} .oca-ts-k2{{transform-origin:9px 17px}}
PLAY .oca-ts-k1{{animation:oca-ts-knob .5s {BOUNCE} both}}
PLAY .oca-ts-k2{{animation:oca-ts-knob .5s .12s {BOUNCE} both}}
@keyframes oca-ts-knob{{0%{{transform:none}}40%{{transform:translateY(-2.6px) scale(1.25)}}100%{{transform:none}}}}
""")

TAB_SHARED = f"""
@keyframes oca-tab-squash{{0%{{transform:none}}30%{{transform:scale(1.1,.86)}}60%{{transform:scale(.94,1.07)}}100%{{transform:none}}}}
@keyframes oca-tab-hop{{0%,100%{{transform:none}}40%{{transform:translateY(-2.2px)}}}}
@keyframes oca-tab-pop{{0%{{transform:scale(0)}}60%{{transform:scale(1.35)}}100%{{transform:none}}}}
"""

# ---------------------------------------------------------------- logo: intro + loader
LOGO_FRAME = ("M144.62 217.38 H91.62 A54 54 0 0 1 37.62 163.38 V91.38 A54 54 0 0 1 91.62 37.38 H163.62 A54 54 0 0 1 217.62 91.38 "
              "V163.38 A11 11 0 0 1 195.62 163.38 V101.38 A14 14 0 0 0 181.62 87.38 H73.62 A14 14 0 0 0 59.62 101.38 V163.38 "
              "A32 32 0 0 0 91.62 195.38 H144.62 A11 11 0 0 1 144.62 217.38 Z")
def _cell(x, y):
    return (f"M{x} {y} H{x + 10} A5 5 0 0 1 {x + 15} {y + 5} V{y + 15} A5 5 0 0 1 {x + 10} {y + 20} H{x} "
            f"A5 5 0 0 1 {x - 5} {y + 15} V{y + 5} A5 5 0 0 1 {x} {y} Z")
LOGO_CELLS = [(86.62, 161.38), (86.62, 129.38), (86.62, 97.38), (122.62, 97.38), (158.62, 97.38)]  # walk: up the left, then across
LOGO_HAND = "M119.85 147.15 L211.85 239.15 A11 11 0 0 0 227.4 223.6 L135.4 131.6 A11 11 0 0 0 119.85 147.15 Z"
LOGO_BELL_L = "M77.47 22.55 A29 29 0 0 0 30.55 56.64 Z"
LOGO_BELL_R = "M224.7 56.64 A29 29 0 0 0 177.78 22.55 Z"
CAL_FILL = 'style="fill:var(--oc-logo-calendar,var(--oc-text,#16142E))"'
CUE_FILL = 'style="fill:var(--oc-logo-cue,var(--oc-accent,#FF4F1A))"'

def logo_markup(prefix):
    cells = "".join(f'<path class="{prefix}-c" d="{_cell(x, y)}" style="--i:{i};fill:var(--oc-logo-calendar,var(--oc-text,#16142E))"/>'
                    for i, (x, y) in enumerate(LOGO_CELLS))
    return (f'<path class="{prefix}-page" {CAL_FILL} d="{LOGO_FRAME}"/>' + cells
            + f'<path class="{prefix}-hand" {CUE_FILL} d="{LOGO_HAND}"/>'
            + f'<path class="{prefix}-bl" {CUE_FILL} d="{LOGO_BELL_L}"/><path class="{prefix}-br" {CUE_FILL} d="{LOGO_BELL_R}"/>')

A["logo-intro"] = dict(kind="once", dur=1700, hold=1300, root=LOGO_ROOT, logo=True,
    use="boot splash, onboarding welcome, About; ends on the exact static logo. Add .is-looping to keep ringing the bells (boot)", markup=logo_markup("oca-li"),
    css=f"""
.oca-li-page{{transform-origin:128px 128px}} .oca-li-c{{transform-box:fill-box;transform-origin:center}}
.oca-li-hand{{transform-origin:127.6px 139.4px}} .oca-li-bl{{transform-origin:56px 42px}} .oca-li-br{{transform-origin:200px 42px}}
PLAY .oca-li-page{{animation:oca-li-page .55s {BOUNCE} both}}
PLAY .oca-li-c{{animation:oca-li-cell .38s calc(.26s + var(--i) * 70ms) {BOUNCE} both}}
PLAY .oca-li-hand{{animation:oca-li-hand .6s .62s {BOUNCE} both}}
PLAY .oca-li-bl{{animation:oca-li-drop .3s 1.05s {OUT} both,oca-li-ring-l .55s 1.3s linear both}}
PLAY .oca-li-br{{animation:oca-li-drop .3s 1.1s {OUT} both,oca-li-ring-r .55s 1.35s linear both}}
.oc-anim.is-looping .oca-li-bl{{animation:oca-li-drop .3s 1.05s {OUT} both,oca-li-ring-l 2.4s 1.3s linear infinite both}}
.oc-anim.is-looping .oca-li-br{{animation:oca-li-drop .3s 1.1s {OUT} both,oca-li-ring-r 2.4s 1.35s linear infinite both}}
@keyframes oca-li-page{{0%{{opacity:0;transform:scale(.55)}}35%{{opacity:1}}100%{{transform:none}}}}
@keyframes oca-li-cell{{0%{{opacity:0;transform:scale(0)}}100%{{opacity:1;transform:none}}}}
@keyframes oca-li-hand{{0%{{opacity:0;transform:rotate(-180deg) scale(.4)}}25%{{opacity:1}}100%{{transform:none}}}}
@keyframes oca-li-drop{{0%{{opacity:0;transform:translateY(-34px)}}100%{{opacity:1;transform:none}}}}
@keyframes oca-li-ring-l{{0%{{transform:none}}5%,25%,45%{{transform:rotate(-14deg)}}15%,35%,55%{{transform:rotate(9deg)}}65%,100%{{transform:none}}}}
@keyframes oca-li-ring-r{{0%{{transform:none}}5%,25%,45%{{transform:rotate(14deg)}}15%,35%,55%{{transform:rotate(-9deg)}}65%,100%{{transform:none}}}}
""")

A["logo-loader"] = dict(kind="loop", dur=1500, root=LOGO_ROOT, logo=True,
    use="long waits ≥ 40 px: first sync, import, boot after the intro (replaces the pulsing logo)", markup=logo_markup("oca-ll"),
    css=f"""
.oca-ll-hand{{transform-origin:127.6px 139.4px}} .oca-ll-bl{{transform-origin:56px 42px}} .oca-ll-br{{transform-origin:200px 42px}}
PLAY .oca-ll-c{{animation:oca-ll-cell 1.5s calc(var(--i) * 120ms) {INOUT} {IT} both}}
PLAY .oca-ll-hand{{animation:oca-ll-tick 1.5s .62s {BOUNCE} {IT} both}}
PLAY .oca-ll-bl{{animation:oca-li-ring-l 1.5s .85s linear {IT} both}}
PLAY .oca-ll-br{{animation:oca-li-ring-r 1.5s .85s linear {IT} both}}
@keyframes oca-ll-cell{{0%,62%,100%{{opacity:1}}12%,34%{{opacity:.22}}}}
@keyframes oca-ll-tick{{0%,30%,100%{{transform:none}}12%{{transform:rotate(-14deg)}}}}
""")
# The loader's ring uses shorter keyframes in a 1.5 s loop: reuse oca-li-ring-* (they rest from 65 %).

BASE = """/* OnCue motion pack: animated icons. Generated - edit the source in branding/icon-pack-v2/source. */
.oc-anim{overflow:visible}
.oc-anim *{transform-box:view-box}
.oc-anim.is-looping{--oca-iter:infinite}
@media (prefers-reduced-motion:reduce){.oc-anim,.oc-anim *{animation:none!important;transition:none!important}}
"""
# Trigger: one-shot on .is-playing, loop on .is-looping, and tab icons play by themselves inside an active NavLink.
PLAY_SEL = ":is(.oc-anim.is-playing,.oc-anim.is-looping,.active .oc-anim[data-play=active])"

def build_css():
    parts = [BASE, TAB_SHARED.strip()]
    for name, a in A.items():
        parts.append(f"/* {name}: {a['use']} */" + a["css"].replace("PLAY", PLAY_SEL))
    return "\n".join(parts)

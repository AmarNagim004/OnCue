# OnCue icon pack v2: UI icons (monoline). 24 px grid, 2 px round stroke, currentColor.
# Drawing conventions copied from the v1 kit: big shapes rx 3-4, small dots r 1.15 filled,
# "day cells" = 2.5 px rounded squares rx 0.7 (from the logo).
import math

DOT = 'fill="currentColor" stroke="none"'

def cell(x, y, s=2.5, rx=0.7):
    return f'<rect x="{x}" y="{y}" width="{s}" height="{s}" rx="{rx}" {DOT}/>'

def dot(cx, cy, r=1.15):
    return f'<circle cx="{cx}" cy="{cy}" r="{r}" {DOT}/>'

def star_path(cx, cy, ro, ri, n=5, rot=-90):
    pts = []
    for i in range(n * 2):
        r = ro if i % 2 == 0 else ri
        a = math.radians(rot + i * 180 / n)
        pts.append(f"{cx + r * math.cos(a):.2f} {cy + r * math.sin(a):.2f}")
    return "M" + " L".join(pts) + "Z"

CAL = '<rect x="3" y="4.5" width="18" height="16.5" rx="4"/><path d="M3 9.5h18M8 2.5v4M16 2.5v4"/>'
PHONE = '<rect x="7.5" y="3" width="9" height="18" rx="2.5"/><path d="M11 18h2"/>'
CLIP = ('<path d="M15.5 4.5h1a3 3 0 0 1 3 3V18a3 3 0 0 1-3 3h-9a3 3 0 0 1-3-3V7.5a3 3 0 0 1 3-3h1"/>'
        '<rect x="8.5" y="2.5" width="7" height="4" rx="1.5"/>')
FOLDER = 'M3 7.5A2.5 2.5 0 0 1 5.5 5h3.4a2 2 0 0 1 1.6.8L12 7.5h6.5A2.5 2.5 0 0 1 21 10v7.5a2.5 2.5 0 0 1-2.5 2.5h-13A2.5 2.5 0 0 1 3 17.5Z'
CLOUD = 'M7.5 19.5h9.5a4.25 4.25 0 0 0 .55-8.46A5.75 5.75 0 0 0 6.6 10.05 4.75 4.75 0 0 0 7.5 19.5Z'

# ---- 1. Replacements for the Lucide fallbacks (same names, so call sites don't change) ----
REPLACEMENTS = {
    "thumbtack": '<path d="M9 3h6M10 3v5.3l-3.3 3.6a1.2 1.2 0 0 0 .9 2h8.8a1.2 1.2 0 0 0 .9-2L14 8.3V3"/><path d="M12 14v7"/>',
    "folder": f'<path d="{FOLDER}"/>',
    "star": f'<path d="{star_path(12, 12.8, 9.4, 4.3)}"/>',
    "inbox": '<path d="M3 13.5h4.6l1.6 2.5h5.6l1.6-2.5H21"/><path d="M5.3 6.4A2.5 2.5 0 0 1 7.6 4.5h8.8a2.5 2.5 0 0 1 2.3 1.9L21 13.5v4a3 3 0 0 1-3 3H6a3 3 0 0 1-3-3v-4Z"/>',
    "sparkles": ('<path d="M10 3.5c.6 3.9 2.6 5.9 6.5 6.5-3.9.6-5.9 2.6-6.5 6.5-.6-3.9-2.6-5.9-6.5-6.5 3.9-.6 5.9-2.6 6.5-6.5Z"/>'
                 '<path d="M18 14.5c.3 1.6 1.2 2.5 2.8 2.8-1.6.3-2.5 1.2-2.8 2.8-.3-1.6-1.2-2.5-2.8-2.8 1.6-.3 2.5-1.2 2.8-2.8Z"/>'
                 + dot(18.8, 5.2)),
    "palette": ('<path d="M12 3a9 9 0 0 0 0 18c1.3 0 2-.9 2-1.9 0-1.3-1.2-1.6-1.2-2.8 0-1 .8-1.8 1.9-1.8H17a4 4 0 0 0 4-4C21 6.6 17 3 12 3Z"/>'
                + dot(7.6, 11.6, 1.3) + dot(9.6, 7.6, 1.3) + dot(14.6, 7.4, 1.3)),
    "external-link": '<path d="M14 4h6v6M20 4l-8.5 8.5"/><path d="M18 14v3.5a3 3 0 0 1-3 3H6.5a3 3 0 0 1-3-3V9a3 3 0 0 1 3-3H10"/>',
    "smartphone": PHONE,
    "monitor-smartphone": ('<path d="M12.5 15.5h-7A2.5 2.5 0 0 1 3 13V6.5A2.5 2.5 0 0 1 5.5 4h10A2.5 2.5 0 0 1 18 6.5v1.5"/>'
                           '<path d="M7.5 20h5M10 15.5V20"/><rect x="15" y="10.5" width="6.5" height="10.5" rx="2"/>'),
    "arrow-left": '<path d="M19 12H5M11 5.5 4.5 12l6.5 6.5"/>',
    "arrow-right": '<path d="M5 12h14M13 5.5l6.5 6.5-6.5 6.5"/>',
    "arrow-up": '<path d="M12 19V5M5.5 11 12 4.5l6.5 6.5"/>',
    "arrow-down": '<path d="M12 5v14M5.5 13l6.5 6.5 6.5-6.5"/>',
    "bold": '<path d="M7 4.5h5.75a3.75 3.75 0 0 1 0 7.5H7ZM7 12h6.75a4 4 0 0 1 0 8H7Z"/>',
    "list": '<path d="M10 6.5h10M10 12h10M10 17.5h10"/>' + cell(3.75, 5.25) + cell(3.75, 10.75) + cell(3.75, 16.25),
    "list-checks": '<path d="M3.5 6.5l1.8 1.8 3.2-3.3M3.5 13l1.8 1.8 3.2-3.3M12 7h8.5M12 13.5h8.5M12 19h8.5"/>' + cell(4.25, 17.75),
    "eye-off": ('<path d="M10.5 5.6A9 9 0 0 1 12 5.5c4.6 0 7.9 3.4 9.5 6.5a13 13 0 0 1-2.4 3.2M6.7 6.7C4.8 8 3.4 9.9 2.5 12c1.6 3.1 4.9 6.5 9.5 6.5a9.4 9.4 0 0 0 4.9-1.4"/>'
                '<path d="M9.9 9.9a3 3 0 0 0 4.2 4.2M3.5 3.5l17 17"/>'),
    "minus": '<path d="M5 12h14"/>',
    "user": '<circle cx="12" cy="8" r="4"/><path d="M4.5 20.5a7.5 7.5 0 0 1 15 0"/>',
    "log-out": '<path d="M9.5 20.5h-3a3 3 0 0 1-3-3v-11a3 3 0 0 1 3-3h3"/><path d="M15.5 7.5 20 12l-4.5 4.5M20 12H9.5"/>',
    "cloud": f'<path d="{CLOUD}"/>',
    "mail": '<rect x="3" y="5" width="18" height="14" rx="3.5"/><path d="M3.8 7.8l7.1 4.9a2 2 0 0 0 2.2 0l7.1-4.9"/>',
    "lock": '<rect x="4.5" y="10.5" width="15" height="10.5" rx="3"/><path d="M8 10.5v-3a4 4 0 0 1 8 0v3"/>' + dot(12, 15.75, 1.4),
    "server": ('<rect x="3.5" y="3.5" width="17" height="7.5" rx="2.5"/><rect x="3.5" y="13" width="17" height="7.5" rx="2.5"/>'
               '<path d="M13 7.25h3.5M13 16.75h3.5"/>' + dot(7.5, 7.25) + dot(7.5, 16.75)),
    "delete-left": ('<path d="M8.7 5.5h10.3a2.5 2.5 0 0 1 2.5 2.5v8a2.5 2.5 0 0 1-2.5 2.5H8.7a2 2 0 0 1-1.5-.7L2.5 12l4.7-5.8a2 2 0 0 1 1.5-.7Z"/>'
                    '<path d="M11.5 9.5l5 5M16.5 9.5l-5 5"/>'),
    "volume": '<path d="M4 9.5h3l5-4v13l-5-4H4Z"/><path d="M16 9a4.2 4.2 0 0 1 0 6"/>',
    "stop": '<rect x="5.5" y="5.5" width="13" height="13" rx="3.5"/>',
    "keyboard": ('<rect x="2.5" y="5.5" width="19" height="13" rx="3"/><path d="M8.5 15.25h7"/>'
                 + "".join(cell(x, 8.4, 2, 0.6) for x in (5.6, 9.1, 12.6, 16.1))
                 + cell(5.6, 14.25, 2, 0.6) + cell(16.4, 14.25, 2, 0.6)),
    "tag": ('<path d="M3.5 5.5v5.3a2 2 0 0 0 .6 1.4l8.2 8.2a2 2 0 0 0 2.8 0l5.3-5.3a2 2 0 0 0 0-2.8l-8.2-8.2a2 2 0 0 0-1.4-.6H5.5a2 2 0 0 0-2 2Z"/>'
            + dot(8, 8, 1.4)),
    "undo": '<path d="M8.5 13.5 4 9l4.5-4.5"/><path d="M4 9h10.5a5.5 5.5 0 0 1 0 11H11"/>',
    "briefcase": ('<rect x="2.5" y="7" width="19" height="13.5" rx="3"/><path d="M8.5 7V5.5a2 2 0 0 1 2-2h3a2 2 0 0 1 2 2V7"/>'
                  '<path d="M2.5 12.5h7.5M14 12.5h7.5"/><rect x="10" y="11" width="4" height="3" rx="1"/>'),
    "clipboard-paste": CLIP + '<path d="M12 10.5v6.5M9.25 14.25 12 17l2.75-2.75"/>',
    "paperclip": '<path d="M20 11.5l-7.6 7.6a4.9 4.9 0 0 1-7-7L13 4.5a3.3 3.3 0 0 1 4.7 4.7L10.1 16.8a1.6 1.6 0 0 1-2.3-2.3l6.9-6.8"/>',
    "flag": '<path d="M5 21V3.5"/><path d="M5 4h11.3a1 1 0 0 1 .8 1.6L14.6 9l2.5 3.4a1 1 0 0 1-.8 1.6H5"/>',
    "gauge": '<path d="M4.3 18a9 9 0 1 1 15.4 0"/><path d="M12 14l4.2-4.7"/><path d="M12 6.5v1M6.7 8.7l.7.7M17.3 8.7l-.7.7M5.5 13.5h1M17.5 13.5h1"/>' + dot(12, 14, 1.7),
    "columns": ('<rect x="2.5" y="3.5" width="19" height="17" rx="3.5"/><path d="M8.83 3.5v17M15.17 3.5v17"/>'
                + cell(4.4, 6.75) + cell(4.4, 10.75) + cell(10.75, 6.75) + cell(17.1, 6.75) + cell(17.1, 10.75) + cell(17.1, 14.75)),
    "target": '<circle cx="12" cy="12" r="9"/><circle cx="12" cy="12" r="5"/>' + dot(12, 12, 1.6),
    "zap": '<path d="M13.2 2.8 5 13.2a.6.6 0 0 0 .5 1h5.5l-1.2 7 8.2-10.4a.6.6 0 0 0-.5-1H12Z"/>',
    "grip": "".join(dot(x, y, 1.3) for x in (9, 15) for y in (6, 12, 18)),
}

# ---- 2. New UI icons (Plan, sprints, misc) ----
NEW_UI = {
    "plan": CLIP + '<path d="M8.5 12.25l2.1 2.1 4.4-4.4M9 17.5h6"/>',
    "project": '<path d="M12 3.2 20.8 7.6 12 12 3.2 7.6Z"/><path d="M3.2 12 12 16.4 20.8 12M3.2 16.4 12 20.8l8.8-4.4"/>',
    "sprint": ('<path d="M20 12a8 8 0 1 1-2.3-5.6"/><path d="M18.2 2.8v4h-4"/>'
               '<path d="M12.6 7.8 9.2 12.6h3.3l-1 3.6 3.4-4.8h-3.3Z"/>'),
    "burndown": '<path d="M3.5 3.5V18a2.5 2.5 0 0 0 2.5 2.5h14.5"/><path d="M7.5 7l4 4.5 3-2 3.5 5"/>' + dot(18, 14.5, 1.5),
    "priority": '<path d="M5.5 19.5v-3.5M12 19.5v-8M18.5 19.5V4.5"/>',
    "points": '<path d="M12 2.8l7.8 4.5a1.4 1.4 0 0 1 .7 1.2v7a1.4 1.4 0 0 1-.7 1.2L12 21.2l-7.8-4.5a1.4 1.4 0 0 1-.7-1.2v-7a1.4 1.4 0 0 1 .7-1.2Z"/>'
              '<path d="M12 8.5l3.5 3.5-3.5 3.5-3.5-3.5Z"/>',
    "routine": ('<path d="M19.8 13a8 8 0 0 1-14.2 4.2M4.2 11A8 8 0 0 1 18.4 6.8"/><path d="M18.6 2.8v4h-4M5.4 21.2v-4h4"/>'
                '<path d="M9.2 12.1l1.9 1.9 3.7-3.7"/>'),
    "carry-over": '<path d="M4.5 4v4.5a4 4 0 0 0 4 4h11"/><path d="M15.5 8.5l4 4-4 4"/><path d="M4.5 20h7"/>',
    "deadline": CAL + '<path d="M9.5 18.5v-6h5.3a.5.5 0 0 1 .4.8l-1 1.35 1 1.35a.5.5 0 0 1-.4.8H9.5"/>',
    "copy": '<rect x="8.5" y="8.5" width="12.5" height="12.5" rx="3"/><path d="M15.5 8.5V6a3 3 0 0 0-3-3H6a3 3 0 0 0-3 3v6.5a3 3 0 0 0 3 3h2.5"/>',
    "history": '<path d="M3.5 12a8.5 8.5 0 1 0 2.5-6"/><path d="M5.8 2.8v3.5h3.5"/><path d="M12 7.5V12l3 2"/>',
    "cloud-off": '<path d="M9.5 19.5H7.5a4.75 4.75 0 0 1-.9-9.45c.2-1 .6-1.9 1.2-2.6M10.8 4.9a5.75 5.75 0 0 1 6.75 6.15A4.25 4.25 0 0 1 20 18.3"/><path d="M3.5 3.5l17 17"/>',
    "globe": '<circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c2.4 2.5 3.6 5.5 3.6 9s-1.2 6.5-3.6 9c-2.4-2.5-3.6-5.5-3.6-9S9.6 5.5 12 3Z"/>',
    "celebrate": ('<path d="M4.2 20.6a.6.6 0 0 1-.8-.8l4.4-11 7.4 7.4Z"/><path d="M9.5 13.5l1.5 1.5"/>'
                  '<path d="M14 3.5c.6 1.4-.8 2.4-.2 3.8M20.5 10c-1.4-.6-2.4.8-3.8.2M16 8l3-3"/>'
                  + dot(10.5, 4.2) + dot(19.8, 14.5) + dot(19.5, 3.8, 0.9)),
    "pause": '<path d="M8.5 5.5v13M15.5 5.5v13"/>',
}

# OnCue icon pack v2: "marks" for projects and routines (replace the emoji in Plan).
# Same 24 px grid and 2 px round stroke as the UI icons, plus two extra layers:
#   SOFT  - a 20 % tint of currentColor, gives the mark body (duotone)
#   ACC   - one "cue" detail painted with --oc-icon-accent (defaults to currentColor, so single-colour still works).
#           Like the logo: the calendar layer takes the colour, the cue detail can go Cue Orange.
SOFT = 'fill="currentColor" fill-opacity=".2" stroke="none"'
ACC = 'style="stroke:var(--oc-icon-accent,currentColor)"'
ACCF = 'style="fill:var(--oc-icon-accent,currentColor)" stroke="none"'

def soft(d): return f'<path d="{d}" {SOFT}/>'
def acc(d): return f'<path d="{d}" {ACC}/>'
def accdot(cx, cy, r=1.15): return f'<circle cx="{cx}" cy="{cy}" r="{r}" {ACCF}/>'

def both(d, extra=""):
    """Soft-filled body with an outline on top."""
    return soft(d) + f'<path d="{d}"{extra}/>'

def mirror(d):
    """Not used for parsing - just a reminder that symmetric marks are written out by hand."""
    return d

BRIEFCASE_BODY = "M5.5 7h13a3 3 0 0 1 3 3v7.5a3 3 0 0 1-3 3h-13a3 3 0 0 1-3-3V10a3 3 0 0 1 3-3Z"
PALETTE = "M12 3a9 9 0 0 0 0 18c1.3 0 2-.9 2-1.9 0-1.3-1.2-1.6-1.2-2.8 0-1 .8-1.8 1.9-1.8H17a4 4 0 0 0 4-4C21 6.6 17 3 12 3Z"

MARKS = {
    # ---------------- projects (school, work, making) ----------------
    "mark-books": (
        f'<rect x="3.5" y="5" width="4" height="15" rx="1.3" {SOFT}/><rect x="3.5" y="5" width="4" height="15" rx="1.3"/>'
        '<rect x="7.5" y="3.5" width="4" height="16.5" rx="1.3"/>'
        f'<g transform="rotate(16 13 20)"><rect x="13" y="6" width="3.8" height="14" rx="1.3" {SOFT}/><rect x="13" y="6" width="3.8" height="14" rx="1.3"/></g>'
        + acc("M7.5 7.5h4M7.5 15.5h4")),
    "mark-work": both(BRIEFCASE_BODY) + '<path d="M8.5 7V5.5a2 2 0 0 1 2-2h3a2 2 0 0 1 2 2V7M2.5 12.5h7.5M14 12.5h7.5"/>'
                 + f'<rect x="10" y="11" width="4" height="3" rx="1" {ACC}/>',
    "mark-lab": (soft("M7.3 14.2h9.4l2.5 4.1a1.8 1.8 0 0 1-1.6 2.7H6.4a1.8 1.8 0 0 1-1.6-2.7Z")
                 + '<path d="M9 3h6M10.3 3v5.7L4.8 18.3A1.8 1.8 0 0 0 6.4 21h11.2a1.8 1.8 0 0 0 1.6-2.7l-5.5-9.6V3M7.3 14.2h9.4"/>'
                 + accdot(10.5, 17.5, 1.1) + accdot(13.8, 11.6, 0.85) + accdot(14.2, 18.2, 0.7)),
    "mark-laptop": (both("M6.5 4.5h11A2.5 2.5 0 0 1 20 7v8.5H4V7a2.5 2.5 0 0 1 2.5-2.5Z")
                    + '<path d="M2.5 19.5h19M4 15.5l-1.5 4M20 15.5l1.5 4"/>' + acc("M10 8.3 8 10l2 1.7M14 8.3l2 1.7-2 1.7")),
    "mark-chart": (f'<rect x="3.75" y="12" width="3.2" height="8.5" rx="1.2" {SOFT}/><rect x="3.75" y="12" width="3.2" height="8.5" rx="1.2"/>'
                   f'<rect x="10.4" y="7.5" width="3.2" height="13" rx="1.2" {SOFT}/><rect x="10.4" y="7.5" width="3.2" height="13" rx="1.2"/>'
                   f'<rect x="17.05" y="3.5" width="3.2" height="17" rx="1.2" {SOFT}/><rect x="17.05" y="3.5" width="3.2" height="17" rx="1.2" {ACC}/>'),
    "mark-write": (both("M15 4l5 5L9.5 19.5l-5.5 1 1-5.5Z") + '<path d="M13 6l5 5"/>'
                   + acc("M13.5 20.5c1.2-1 2-1 3 0s1.8 1 3 0")),
    "mark-grad": (both("M12 4l9.5 5-9.5 5-9.5-5Z") + '<path d="M6.5 11.4v4.1c0 1.6 2.5 3 5.5 3s5.5-1.4 5.5-3v-4.1"/>'
                  + acc("M21.5 9v5") + accdot(21.5, 15.6, 1.3)),
    "mark-brain": (soft("M12 5.2A3 3 0 0 0 7.3 6.5 3.2 3.2 0 0 0 4.9 11a3.3 3.3 0 0 0 .6 4.7 3.3 3.3 0 0 0 4.1 3.8A2.5 2.5 0 0 0 12 20.5Z")
                   + '<path d="M12 5.2A3 3 0 0 0 7.3 6.5 3.2 3.2 0 0 0 4.9 11a3.3 3.3 0 0 0 .6 4.7 3.3 3.3 0 0 0 4.1 3.8A2.5 2.5 0 0 0 12 20.5'
                     'a2.5 2.5 0 0 0 2.4-1 3.3 3.3 0 0 0 4.1-3.8 3.3 3.3 0 0 0 .6-4.7 3.2 3.2 0 0 0-2.4-4.5A3 3 0 0 0 12 5.2Zm0 0v15.3"/>'
                   + acc("M15 9.5a2.2 2.2 0 0 0 2 1.8M14.8 15.2a2.4 2.4 0 0 1 2.2-1.6")),
    "mark-art": both(PALETTE) + accdot(7.6, 11.6, 1.45) + accdot(9.6, 7.6, 1.45) + accdot(14.6, 7.4, 1.45),
    "mark-build": (f'<rect x="3" y="13" width="7.5" height="7.5" rx="1.8" {SOFT}/><rect x="3" y="13" width="7.5" height="7.5" rx="1.8"/>'
                   '<rect x="13.5" y="13" width="7.5" height="7.5" rx="1.8"/>'
                   f'<rect x="8.25" y="3.5" width="7.5" height="7.5" rx="1.8" transform="rotate(10 12 7.25)" {ACC}/>'),
    "mark-growth": (soft("M3.5 15.5 8.5 10.5l4 3.5 7.5-8V20.5h-16.5Z")
                    + '<path d="M3.5 15.5 8.5 10.5l4 3.5 7.5-8"/>' + acc("M15 5.5h5v5")),
    "mark-archive": ('<path d="M6 6V5.5a2 2 0 0 1 2-2h2.6a1.5 1.5 0 0 1 1.1.5l1 1H18a2 2 0 0 1 2 2V9"/>'
                     + both("M3 10.5a2.5 2.5 0 0 1 2.5-2.5h3.4a2 2 0 0 1 1.6.8L11.8 10.5h6.7A2.5 2.5 0 0 1 21 13v5a2.5 2.5 0 0 1-2.5 2.5h-13A2.5 2.5 0 0 1 3 18Z")
                     + acc("M9.5 15.5h5")),
    "mark-rocket": (both("M12 2.8c2.8 2 4.2 5 4.2 8.7V16H7.8v-4.5c0-3.7 1.4-6.7 4.2-8.7Z")
                    + '<circle cx="12" cy="9.3" r="1.7"/><path d="M7.8 12.3 5 14.8v3.7l2.8-1.6M16.2 12.3l2.8 2.5v3.7l-2.8-1.6"/>'
                    + acc("M10.3 18.8c0 1.3.6 2.2 1.7 3 1.1-.8 1.7-1.7 1.7-3")),
    "mark-science": (f'<g transform="rotate(-32 10.5 7.5)"><rect x="8.5" y="2" width="4" height="10" rx="1.3" {SOFT}/><rect x="8.5" y="2" width="4" height="10" rx="1.3"/></g>'
                     '<path d="M4 20.5h14M14.6 20.5a6.2 6.2 0 0 0-1.7-10.4M7.5 16.5h5"/>' + acc("M10 13.2v3.3")),
    "mark-note": (both("M6.5 3.5h8A2.5 2.5 0 0 1 17 6v12.5a2.5 2.5 0 0 1-2.5 2.5h-8A2.5 2.5 0 0 1 4 18.5V6a2.5 2.5 0 0 1 2.5-2.5Z")
                  + '<path d="M7.5 8h6M7.5 11.5h6M7.5 15h3"/>' + acc("M19.4 10.6l1.5 1.5-6.4 6.4-2.4.6.6-2.4Z")),
    "mark-sprout": (both("M12 13.5c0-3.6-2.6-6-7-6 0 3.8 2.6 6 7 6Z") + both("M12 11.5c0-4.1 2.9-7 7.5-7 0 4.3-3 7-7.5 7Z")
                    + '<path d="M12 21v-9.5"/>' + acc("M7.5 21h9")),

    # ---------------- routines (day rhythm) ----------------
    "mark-sun": (f'<circle cx="12" cy="12" r="4.5" {SOFT}/><circle cx="12" cy="12" r="4.5" {ACC}/>'
                 '<path d="M12 2.5v2M12 19.5v2M2.5 12h2M19.5 12h2M5.3 5.3l1.4 1.4M17.3 17.3l1.4 1.4M5.3 18.7l1.4-1.4M17.3 6.7l1.4-1.4"/>'),
    "mark-backpack": (both("M12 4.5a6 6 0 0 1 6 6v8a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 6 18.5v-8a6 6 0 0 1 6-6Z")
                      + '<path d="M9.5 5V3.5a1 1 0 0 1 1-1h3a1 1 0 0 1 1 1V5M6 11h12"/>'
                      + f'<rect x="8.5" y="14" width="7" height="4" rx="1.5" {ACC}/>'),
    "mark-run": (both("M3 17.5V13.6a1.5 1.5 0 0 1 1.4-1.5c1.8-.1 3-1.5 3.4-3.4L8 7.5h3.6c.4 1.7 2 3 4 3.2l2.7.4a3.6 3.6 0 0 1 3.2 3.6v.8a2 2 0 0 1-2 2Z")
                 + '<path d="M3 20.5h18.5"/>' + acc("M9.8 10.7l1.6-1.1M11.3 12.7l1.6-1.1")),
    "mark-cook": (f'<circle cx="9.5" cy="12.5" r="6.5" {SOFT}/><circle cx="9.5" cy="12.5" r="6.5"/><path d="M16 12.5h5.5"/>'
                  '<path d="M7.3 9.8c1.2-1 3.1-.8 3.9.4 1.3.2 2.2 1.4 1.8 2.8-.4 1.5-2 2.3-3.5 1.9-1.5.5-3.2-.3-3.5-1.8-.3-1.3.4-2.4 1.3-3.3Z"/>'
                  + accdot(9.6, 12.3, 1.7)),
    "mark-moon": both("M19 14.5A7.8 7.8 0 1 1 9.5 5a6 6 0 0 0 9.5 9.5Z")
                 + acc("M17 3.5c.3 1.4 1 2.1 2.4 2.4-1.4.3-2.1 1-2.4 2.4-.3-1.4-1-2.1-2.4-2.4 1.4-.3 2.1-1 2.4-2.4Z"),
    "mark-clean": ('<path d="M12 2.5v8"/>'
                   + both("M8.6 10.5h6.8a1 1 0 0 1 1 .8l1.6 7a2 2 0 0 1-2 2.2H8a2 2 0 0 1-2-2.2l1.6-7a1 1 0 0 1 1-.8Z")
                   + '<path d="M10.2 16.5v4M13.8 16.5v4"/>' + acc("M7.4 13.5h9.2")),
    "mark-pill": ('<g transform="rotate(-45 12 12)">'
                  f'<path d="M12 8.5H7a3.5 3.5 0 0 0 0 7h5Z" {SOFT}/><rect x="3.5" y="8.5" width="17" height="7" rx="3.5"/>'
                  f'<path d="M12 8.5v7"/><path d="M15 10.8h2" {ACC}/></g>'),
    "mark-box": (soft("M3.5 7.4 12 12v9.2l-8.5-4.6Z")
                 + '<path d="M12 2.8 20.5 7.4v9.2L12 21.2l-8.5-4.6V7.4ZM3.5 7.4 12 12l8.5-4.6M12 12v9.2"/>'
                 + acc("M7.8 5.1 16.2 9.7v3.6")),
    "mark-bike": (f'<circle cx="6" cy="16.5" r="3.8" {SOFT}/><circle cx="18" cy="16.5" r="3.8" {SOFT}/>'
                  '<circle cx="6" cy="16.5" r="3.8"/><circle cx="18" cy="16.5" r="3.8"/>'
                  '<path d="M6 16.5 9.3 9.5M15.4 9.5 18 16.5M8 9.5h3M15.4 9.5l-.9-2.5h2.4"/>'
                  + acc("M9.3 9.5 12.3 16.5H6M9.3 9.5h6.1l-3.1 7")),
    "mark-coffee": (both("M4.5 8.5h11v5.5a5 5 0 0 1-5 5h-1a5 5 0 0 1-5-5Z")
                    + '<path d="M15.5 10h1.5a2.5 2.5 0 0 1 0 5h-1.7M3.5 21.5h13"/>'
                    + acc("M8 2.8c-.9 1 .9 2 0 3.4M11.5 2.8c-.9 1 .9 2 0 3.4")),
    "mark-done": (f'<rect x="3.5" y="3.5" width="17" height="17" rx="5" {SOFT}/><rect x="3.5" y="3.5" width="17" height="17" rx="5"/>'
                  + acc("M8 12.3l2.7 2.7L16 9.6")),

    # ---------------- extras (life) ----------------
    "mark-music": (f'<circle cx="6.5" cy="17.5" r="2.5" {SOFT}/><circle cx="16.5" cy="15.5" r="2.5" {SOFT}/>'
                   '<circle cx="6.5" cy="17.5" r="2.5"/><circle cx="16.5" cy="15.5" r="2.5"/><path d="M9 17.5V5.5l10-2v12"/>'
                   + acc("M9 9l10-2")),
    "mark-gym": (f'<rect x="4.5" y="6.5" width="3.5" height="11" rx="1.5" {SOFT}/><rect x="16" y="6.5" width="3.5" height="11" rx="1.5" {SOFT}/>'
                 '<rect x="4.5" y="6.5" width="3.5" height="11" rx="1.5"/><rect x="16" y="6.5" width="3.5" height="11" rx="1.5"/>'
                 '<path d="M2.5 9.5v5M21.5 9.5v5"/>' + acc("M8 12h8")),
    "mark-heart": both("M12 20.5s-8.5-4.8-8.5-10.6A4.6 4.6 0 0 1 12 7.2a4.6 4.6 0 0 1 8.5 2.7c0 5.8-8.5 10.6-8.5 10.6Z")
                  + acc("M7.2 9.2a2.1 2.1 0 0 1 1.6-1.4"),
    "mark-globe": (f'<circle cx="12" cy="12" r="9" {SOFT}/><circle cx="12" cy="12" r="9"/>'
                   '<path d="M12 3c2.4 2.5 3.6 5.5 3.6 9s-1.2 6.5-3.6 9c-2.4-2.5-3.6-5.5-3.6-9S9.6 5.5 12 3Z"/>' + acc("M3 12h18")),
    "mark-camera": (both("M6 7h1.9l1.3-2.2a1.5 1.5 0 0 1 1.3-.8h3a1.5 1.5 0 0 1 1.3.8L16.1 7H18a3.5 3.5 0 0 1 3.5 3.5V17a3.5 3.5 0 0 1-3.5 3.5H6A3.5 3.5 0 0 1 2.5 17v-6.5A3.5 3.5 0 0 1 6 7Z")
                    + '<circle cx="12" cy="13.5" r="3.6"/>' + accdot(17.8, 10.3, 1.1)),
    "mark-game": (both("M7.5 7h9a5 5 0 0 1 4.9 4l.8 4.3a3 3 0 0 1-5.3 2.5L15 16H9l-1.9 1.8a3 3 0 0 1-5.3-2.5l.8-4.3A5 5 0 0 1 7.5 7Z")
                  + '<path d="M7.5 10v3.5M5.75 11.75h3.5"/>' + accdot(15.6, 12.9, 1.15) + accdot(17.7, 10.6, 1.15)),
    "mark-money": (both("M9.6 7.5C5.6 10 4 13 4 16a4.5 4.5 0 0 0 4.5 4.5h7A4.5 4.5 0 0 0 20 16c0-3-1.6-6-5.6-8.5Z")
                   + '<path d="M9.6 7.5 8.2 4.3a.6.6 0 0 1 .5-.8h6.6a.6.6 0 0 1 .5.8l-1.4 3.2M9.6 7.5h4.8"/>'
                   + f'<circle cx="12" cy="14.8" r="2.6" {ACC}/>'),
    "mark-home": both("M3.5 10.6 11.4 4a1 1 0 0 1 1.2 0l7.9 6.6V18a2.5 2.5 0 0 1-2.5 2.5H6A2.5 2.5 0 0 1 3.5 18Z")
                 + acc("M10 20.5v-4.5a2 2 0 0 1 4 0v4.5"),
    "mark-travel": both("M20.8 3.2c-1-1-2.7-.9-3.7.1l-3.5 3.6-8.2-2.6-1.8 1.8 6.6 4-3.3 3.4-2.7-.4-1.6 1.6 3.5 1.9 1.9 3.5 1.6-1.6-.4-2.7 3.4-3.3 4 6.6 1.8-1.8-2.6-8.2 3.6-3.5c1-1 1.1-2.7.1-3.7Z")
                   + acc("M3 21l1.8-1.8"),
    "mark-shopping": both("M5.5 8h13l-.9 10.7a2.5 2.5 0 0 1-2.5 2.3H8.9a2.5 2.5 0 0 1-2.5-2.3Z") + acc("M9 11V7a3 3 0 0 1 6 0v4"),
    "mark-water": both("M12 3c3.6 4 6.5 7.4 6.5 11a6.5 6.5 0 0 1-13 0C5.5 10.4 8.4 7 12 3Z") + acc("M8.8 14.3a3.3 3.3 0 0 0 2.7 3.2"),
    "mark-pet": (both("M12 11.5c2.6 0 5.5 3.3 5.5 5.6 0 1.8-1.4 2.9-3 2.9-1 0-1.6-.5-2.5-.5s-1.5.5-2.5.5c-1.6 0-3-1.1-3-2.9 0-2.3 2.9-5.6 5.5-5.6Z")
                 + '<ellipse cx="5.2" cy="10.4" rx="1.6" ry="2.1" transform="rotate(-20 5.2 10.4)" fill="currentColor" stroke="none"/>'
                 '<ellipse cx="9.3" cy="6.2" rx="1.6" ry="2.2" fill="currentColor" stroke="none"/>'
                 f'<ellipse cx="14.7" cy="6.2" rx="1.6" ry="2.2" {ACCF}/>'
                 '<ellipse cx="18.8" cy="10.4" rx="1.6" ry="2.1" transform="rotate(20 18.8 10.4)" fill="currentColor" stroke="none"/>'),
}

# Emoji -> mark. Plan keeps storing the emoji (no data migration, older app versions still show the emoji);
# the UI shows the matching mark. Keys are compared after stripping U+FE0F.
EMOJI = {
    "📚": "mark-books", "💼": "mark-work", "🧪": "mark-lab", "💻": "mark-laptop", "📊": "mark-chart", "✍": "mark-write",
    "🎓": "mark-grad", "🧠": "mark-brain", "🎨": "mark-art", "🏗": "mark-build", "📈": "mark-growth", "🗂": "mark-archive",
    "🚀": "mark-rocket", "🔬": "mark-science", "📝": "mark-note", "🌱": "mark-sprout",
    "☀": "mark-sun", "🎒": "mark-backpack", "🏃": "mark-run", "🍳": "mark-cook", "🌙": "mark-moon", "🧹": "mark-clean",
    "💊": "mark-pill", "📦": "mark-box", "🚲": "mark-bike", "☕": "mark-coffee", "✅": "mark-done",
    "🎵": "mark-music", "🏋": "mark-gym", "❤": "mark-heart", "🌍": "mark-globe", "📷": "mark-camera", "🎮": "mark-game",
    "💰": "mark-money", "🏠": "mark-home", "✈": "mark-travel", "🛍": "mark-shopping", "💧": "mark-water", "🐾": "mark-pet",
}
# Aliases people often type for the same idea.
EMOJI_ALIASES = {"🌞": "mark-sun", "🌅": "mark-sun", "📖": "mark-books", "📓": "mark-note", "🗒": "mark-note",
                 "🏃‍♀": "mark-run", "🏃‍♂": "mark-run", "🚴": "mark-bike", "🏋‍♀": "mark-gym", "🏋‍♂": "mark-gym",
                 "💪": "mark-gym", "🎶": "mark-music", "🎧": "mark-music", "🌎": "mark-globe", "🌏": "mark-globe",
                 "🛒": "mark-shopping", "🏡": "mark-home", "🐶": "mark-pet", "🐱": "mark-pet", "🧑‍💻": "mark-laptop",
                 "👩‍💻": "mark-laptop", "👨‍💻": "mark-laptop", "🔭": "mark-science", "⚗": "mark-lab", "💡": "mark-brain",
                 "✔": "mark-done", "☑": "mark-done", "🍵": "mark-coffee", "🥗": "mark-cook", "💵": "mark-money", "🌿": "mark-sprout"}

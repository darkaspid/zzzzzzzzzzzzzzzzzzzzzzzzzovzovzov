#!/usr/bin/env python3
"""Regenerates the tripwire RSI. Usage: python3 tools/make_sprites.py [a|b|c|d]"""
import json, os, sys
from PIL import Image

OUT = os.path.join(os.path.dirname(__file__), '..', 'Resources/Textures/_SoftSim/tripwire.rsi')
# Muted colours, tinted (never black) edges.
PAL = {'.': None,
       'w': (78, 60, 46, 255), 'W': (128, 100, 72, 255), 'V': (160, 130, 94, 255),   # wood
       'm': (66, 70, 80, 255), 'M': (112, 118, 130, 255), 'L': (164, 170, 182, 255), # steel
       'T': (104, 106, 80, 255), 't': (76, 78, 62, 255),                             # tape
       'A': (224, 170, 66, 255), 'a': (128, 102, 58, 255), 'R': (214, 72, 60, 255), 'r': (120, 56, 52, 255),
       'x': (0, 0, 0, 60)}

# core colour, shadow colour
STYLES = {
    'a': ((160, 166, 176, 255), (20, 20, 24, 80)),   # steel string on wooden stakes
    'b': ((60, 62, 68, 255), (190, 196, 206, 70)),   # blackened wire on steel stakes
    'c': ((190, 198, 210, 80), (20, 20, 24, 30)),    # fishing line, stealthy
    'd': ((190, 198, 210, 80), (20, 20, 24, 30)),    # fishing line on the steel stakes of b
}

STAKES = {
    'a': [".VW.",
          "wVWw",
          "wWWw",
          ".Ww.",
          ".wwx",
          "..xx"],
    'b': [".LM.",
          "mLMm",
          ".Mm.",
          "LMMm",
          "mmmx"],
    'c': ["LM",
          "mx"],
}
STAKES['d'] = STAKES['b']

def stamp(im, x, y, rows):
    for j, row in enumerate(rows):
        for i, ch in enumerate(row):
            if PAL[ch]:
                im.alpha_composite(Image.new('RGBA', (1, 1), PAL[ch]), (x + i, y + j))

def blank():
    return Image.new('RGBA', (32, 32))

def wire(mask, style):
    """One solid pixel line with a one pixel edge under it. No dashes or dots."""
    im = blank()
    core, edge = STYLES[style]
    # IconSmooth flags: N=1 S=2 E=4 W=8; image y grows downwards
    arms = ((1, range(0, 16), True), (2, range(15, 32), True), (4, range(15, 32), False), (8, range(0, 16), False))
    for bit, span, vertical in arms:
        if mask & bit:
            for i in span:
                im.putpixel((15, i) if vertical else (i, 15), core)
                im.putpixel((16, i) if vertical else (i, 16), edge)
    return im

def stake(style):
    im = blank()
    rows = STAKES[style]
    stamp(im, 16 - len(rows[0]) // 2, 13 if len(rows) > 2 else 15, rows)
    return im

# Tape strips around the half-scale device, lamp beside it.
MOUNT = ["Tt......Tt",
         "TTt....tTT",
         ".xx....xx."]
LAMP = lambda c: [c + c, "xx"]

def reel():
    """A wooden spool seen from the side with wire wound on it and a loose end."""
    im = blank()
    stamp(im, 9, 9, [
        ".wwwwwwwwww...",
        "wVVVVVVVVWWw..",
        ".wwwwwwwwww...",
        "..mLLLLLLm....",
        "..mMMMMMMm....",
        "..mLLLLLLm....",
        "..mMMMMMMm....",
        "..mLLLLLLmm...",
        "..mMMMMMMm.m..",
        ".wwwwwwwwww.m.",
        "wVVVVVVVVWWw.m",
        "wWWWWWWWWWWw..",
        ".wwwwwwwwwwx..",
        "..xxxxxxxxxx..",
    ])
    return im

def sheet(frames):
    im = Image.new('RGBA', (32 * len(frames), 32))
    for i, f in enumerate(frames):
        im.paste(f, (32 * i, 0))
    return im

def with_stamp(x, y, rows):
    im = blank()
    stamp(im, x, y, rows)
    return im

def build(style='d'):
    os.makedirs(OUT, exist_ok=True)
    states = {f'tripcable_{m}': wire(m, style) for m in range(16)}
    states['post'] = stake(style)
    states['mount'] = with_stamp(11, 15, MOUNT)
    states['coil'] = reel()
    lamps = {
        'led_arming': ([with_stamp(19, 13, LAMP('A')), with_stamp(19, 13, LAMP('a'))], [0.3, 0.3]),
        'led_armed': ([with_stamp(19, 13, LAMP('r')), with_stamp(19, 13, LAMP('R'))], [2.2, 0.1]),
    }
    meta = []
    for name, im in states.items():
        im.save(f'{OUT}/{name}.png')
        meta.append({'name': name})
    for name, (frames, delays) in lamps.items():
        sheet(frames).save(f'{OUT}/{name}.png')
        meta.append({'name': name, 'delays': [delays]})
    with open(f'{OUT}/meta.json', 'w') as f:
        json.dump({'version': 1, 'license': 'CC-BY-SA-3.0', 'copyright': 'SoftSim contributors, 2026',
                   'size': {'x': 32, 'y': 32}, 'states': meta}, f, indent=2)
    return states, lamps

GRENADE = 'Objects/Weapons/Grenades/flashbang.rsi/icon.png'

def preview(textures, out):
    """Rows are styles a, b, c; steel floor on the left, plating on the right. Native pixels at 4x."""
    def tile(name):
        return Image.open(f'{textures}/{name}').convert('RGBA').crop((0, 0, 32, 32))
    steel, plating = tile('Tiles/steel.png'), tile('Tiles/plating.png')
    grenade = blank()
    grenade.paste(tile(GRENADE).resize((16, 16), Image.NEAREST), (8, 8))
    sheet_ = Image.new('RGBA', (32 * 8, 32 * 2), (255, 255, 255, 255))
    for row, style in enumerate('d'):
        states, lamps = build(style)
        top = row * 68
        for x in range(8):
            for y in range(2):
                sheet_.paste(steel if x < 4 else plating, (x * 32, top + y * 32))
        def put(im, x, y):
            sheet_.alpha_composite(im, (x * 32, top + y * 32))
        for x0 in (0, 4):
            for x, m in enumerate((4, 12, 10)):
                put(states[f'tripcable_{m}'], x0 + x, 0)
            put(states['tripcable_1'], x0 + 2, 1)
            for x, y in ((0, 0), (2, 0), (2, 1)):
                put(states['post'], x0 + x, y)
            put(states['mount'], x0 + 1, 0)
            put(grenade, x0 + 1, 0)
            put(lamps['led_armed'][0][1], x0 + 1, 0)
            put(states['coil'], x0 + 3, 1)
    sheet_.resize((sheet_.width * 4, sheet_.height * 4), Image.NEAREST).save(out)

if __name__ == '__main__':
    # python3 tools/make_sprites.py [a|b|c|d]  or  --preview Resources/Textures out.png
    if sys.argv[1:2] == ['--preview']:
        preview(sys.argv[2], sys.argv[3])
        build('d')
    else:
        build(sys.argv[1] if len(sys.argv) > 1 else 'd')

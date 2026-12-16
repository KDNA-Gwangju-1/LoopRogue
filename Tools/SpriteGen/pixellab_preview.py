"""pixellab_hero.py 결과 미리보기: 바탕화면\\픽셀랩 용사\\<세트>\\files -> <세트>\\_미리보기.png
행 = 동작/방향, 열 = 프레임. 맨 앞 칸은 게임의 지금 그림(같은 동작 첫 프레임) 비교용. 4배 nearest."""
import os, sys, glob
from PIL import Image, ImageDraw, ImageFont
OUT = os.path.join(os.path.expanduser('~'), 'OneDrive', 'Desktop', '픽셀랩 용사')
SPR = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'Assets', 'Resources', 'Sprites'))
ORDER = ['idle', 'walk', 'attack', 'dash', 'spin']; DIRS = ['south', 'east', 'north', 'west']
def sheet(name, K=3):
    root = glob.glob(os.path.join(OUT, name, 'files', '*', 'animations'))[0]
    ALT = {'idle': ['idle_sk', 'breathing_idle', 'breathing-idle']}
    pick = {a: next((b for b in ALT.get(a, []) + [a + '_sk', a] if os.path.isdir(os.path.join(root, b))), a) for a in ORDER}
    rows = [(a, d) for a in ORDER for d in DIRS if os.path.isdir(os.path.join(root, pick[a], d))]
    fr = {r: sorted(glob.glob(os.path.join(root, pick[r[0]], r[1], 'frame_*.png'))) for r in rows}
    S = max(Image.open(fr[r][0]).size[0] for r in rows); n = max(len(v) for v in fr.values())
    LW = 150; cell = S * K + 6
    c = Image.new('RGB', (LW + cell * (n + 1) + 20, cell * len(rows) + 10), (52, 52, 68)); dr = ImageDraw.Draw(c)
    F = ImageFont.truetype('C:/Windows/Fonts/malgunbd.ttf', 22)
    for i, r in enumerate(rows):
        y = 5 + i * cell; dr.text((8, y + cell // 2 - 12), f'{r[0]} {r[1]}', fill='white', font=F)
        g = os.path.join(SPR, name, f'{r[0]}_{r[1]}_0.png')
        if os.path.exists(g):
            im = Image.open(g).convert('RGBA'); im = im.resize((im.width * K, im.height * K), Image.NEAREST)
            bg = Image.new('RGBA', (cell - 6, cell - 6), (90, 70, 70, 255)); bg.alpha_composite(im, ((bg.width - im.width) // 2, (bg.height - im.height) // 2)); c.paste(bg.convert('RGB'), (LW, y))
        for j, f in enumerate(fr[r]):
            im = Image.open(f).convert('RGBA'); im = im.resize((im.width * K, im.height * K), Image.NEAREST)
            bg = Image.new('RGBA', (cell - 6, cell - 6), (52, 52, 68, 255)); bg.alpha_composite(im, ((bg.width - im.width) // 2, (bg.height - im.height) // 2)); c.paste(bg.convert('RGB'), (LW + 20 + (j + 1) * cell, y))
    p = os.path.join(OUT, name, '_미리보기.png'); c.save(p); print(p, c.size, 'frame size', S); return p
if __name__ == '__main__':
    for n in sys.argv[1:] or ['HeroHQ']: sheet(n)

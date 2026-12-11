"""PixelLab 장비 아이콘 - 고퀄 용사(HeroHQ{등급})가 실제로 입고 든 것처럼 (2026-12-10 사용자: "고퀄 모드 캐릭터가 착용한 느낌").
등급마다 한 번(10회): 그 등급 용사 그림 + 그 등급 칼을 그림체 참고로 넣고, 검 5·갑옷 5·반지 5 후보를 한 시트에 그린다.

  python pixellab_equip.py Common Legendary   -> 고른 등급만
  python pixellab_equip.py all                -> 10등급 (약 100회)
결과: 바탕화면\\픽셀랩 용사\\장비_용사풍\\Equip_<종류>_<등급>_v<n>.png + _미리보기.png
"""
import base64, io, json, os, sys, time, urllib.request
from PIL import Image
import pixellab_hero as H

OUT = os.path.join(H.OUT, '장비_용사풍')
N = 5  # 종류마다 후보 수 (5x3=15칸 + 남는 1칸)

# (영문 등급, 한글, 용사 폴더, 갑옷 설명, 칼 설명, 반지 보석/색)
GRADES = [
    ('Common', '일반', 'HeroHQ', 'silver steel plate armor over a blue tunic', 'plain silver steel sword', 'plain silver ring'),
    ('Uncommon', '고급', 'HeroHQ1', 'green tunic with brown leather straps and pauldrons', 'steel sword with a brass guard', 'bronze ring with a small green stone'),
    ('Rare', '희귀', 'HeroHQ2', 'polished steel plate armor with a blue cape and blue cloth', 'bright steel sword with blue grip', 'silver ring with a blue sapphire'),
    ('Epic', '영웅', 'HeroHQ3', 'white and lavender plate armor with purple trim', 'lilac purple crystal sword', 'silver ring with a purple amethyst'),
    ('Legendary', '전설', 'HeroHQ4', 'shining golden plate armor with an orange-red plume and cape', 'golden sword', 'gold ring with an orange fire gem'),
    ('Mythic', '신화', 'HeroHQ5', 'crimson red horned demon plate armor', 'jagged blood red sword', 'dark red ring with a ruby'),
    ('Ancient', '고대', 'HeroHQ6', 'jade teal green armor with gold trim', 'teal jade sword with gold guard', 'gold ring with a teal jade stone'),
    ('Transcendent', '초월', 'HeroHQ7', 'violet purple armor with gold ornaments', 'deep indigo violet sword', 'gold ring with a violet gem'),
    ('Eternal', '영원', 'HeroHQ8', 'white and gold holy robe armor', 'pale white sword with iridescent shine', 'white gold ring with a glowing pearl'),
    ('Unknown', 'Unknown', 'HeroHQ9', 'black cosmic galaxy armor with gold trim', 'rainbow galaxy sword', 'black ring with a galaxy gem'),
]
STYLE = 'single equipment icon, centered, no background, no character, no text, same pixel art style as the hero'


def b64(im):
    buf = io.BytesIO(); im.save(buf, 'PNG'); return {'type': 'base64', 'base64': base64.b64encode(buf.getvalue()).decode(), 'format': 'png'}


def refs(folder, g):
    out = [Image.open(os.path.join(H.SPR, folder, f'idle_{d}_0.png')).convert('RGBA') for d in ('south', 'east')]
    s = Image.open(os.path.join(H.SPR, f'HeroHQSword{g}', 'a_16.png')).convert('RGBA'); s = s.crop(s.getbbox())
    k = max(1, 60 // max(s.size)); s = s.resize((s.width * k, s.height * k), Image.NEAREST)
    c = Image.new('RGBA', (64, 64)); c.alpha_composite(s, ((64 - s.width) // 2, (64 - s.height) // 2)); out.append(c)
    return [b64(i) for i in out]


def main():
    want = [a for a in sys.argv[1:] if not a.startswith('--')]
    sel = GRADES if want == ['all'] else [g for g in GRADES if g[0] in want]
    os.makedirs(OUT, exist_ok=True)
    sp = os.path.join(OUT, 'state.json'); st = json.load(open(sp, encoding='utf8')) if os.path.exists(sp) else {}
    save = lambda: json.dump(st, open(sp, 'w', encoding='utf8'), ensure_ascii=False, indent=1)
    cl = H.Client(H.token(), print)
    for i, (g, ko, folder, armor, sword, ring) in enumerate(GRADES):
        if (g, ko, folder, armor, sword, ring) not in sel or g in st: continue
        slots = [(f'Equip_Weapon_{g}_v{n}', f'{sword}, the sword this hero carries. {STYLE}') for n in range(1, N + 1)] \
              + [(f'Equip_Armor_{g}_v{n}', f'{armor}, empty body armor this hero wears, shown on its own. {STYLE}') for n in range(1, N + 1)] \
              + [(f'Equip_Accessory_{g}_v{n}', f'{ring}, matching this hero\'s armor colors. {STYLE}') for n in range(1, N + 1)]
        r = cl.req('POST', '/create-1-direction-object', submit=True, body={
            'description': f'{g.lower()} grade equipment icons of this hero. {STYLE}', 'view': 'top-down',
            'style_images': refs(folder, i), 'item_descriptions': [d for _, d in slots]})
        st[g] = {'object_id': r['object_id'], 'slots': [s for s, _ in slots]}; save(); print(f'요청 {g}: {r["object_id"]}', flush=True)
    for g in [x[0] for x in sel]:
        b = st.get(g)
        if not b or b.get('done'): continue
        while True:
            o = cl.req('GET', f'/objects/{b["object_id"]}'); s = o.get('status')
            if s in ('review', 'completed'):
                for slot, u in zip(b['slots'], o.get('frame_urls') or []):
                    for t in range(6):
                        try: data = urllib.request.urlopen(urllib.request.Request(u, headers={'User-Agent': 'Mozilla/5.0'}), timeout=60).read(); break
                        except Exception as e: print('   다시 받기', e); time.sleep(10)
                    open(os.path.join(OUT, slot + '.png'), 'wb').write(data)
                b['done'] = True; save(); print(f'  {g} 받음', flush=True); break
            if s == 'failed': print(f'  {g} 실패 {o}'); b['done'] = True; save(); break
            time.sleep(10)
    preview()


def preview():
    from PIL import ImageDraw, ImageFont
    F = ImageFont.truetype('C:/Windows/Fonts/malgunbd.ttf', 18); K = 2; cs = 64 * K + 6
    rows = [g for g in GRADES if os.path.exists(os.path.join(OUT, f'Equip_Weapon_{g[0]}_v1.png'))]
    W = 150 + cs + 20 + 3 * (N * cs + 20); c = Image.new('RGB', (W, 40 + len(rows) * (cs + 6)), (52, 52, 68)); d = ImageDraw.Draw(c)
    for j, t in enumerate(['검', '갑옷', '반지']): d.text((150 + cs + 20 + j * (N * cs + 20) + N * cs // 2, 18), t, fill='white', font=F, anchor='mm')
    d.text((150 + cs // 2, 18), '용사', fill='white', font=F, anchor='mm')
    for r, (g, ko, folder, *_) in enumerate(rows):
        y = 40 + r * (cs + 6); d.text((8, y + cs // 2), ko, fill='white', font=F, anchor='lm')
        h = Image.open(os.path.join(H.SPR, folder, 'idle_south_0.png')).convert('RGBA'); h = h.resize((h.width * K, h.height * K), Image.NEAREST)
        bg = Image.new('RGBA', (cs - 6, cs - 6), (90, 70, 70, 255)); bg.alpha_composite(h, ((bg.width - h.width) // 2, (bg.height - h.height) // 2)); c.paste(bg.convert('RGB'), (150, y))
        for j, kind in enumerate(('Weapon', 'Armor', 'Accessory')):
            for n in range(1, N + 1):
                p = os.path.join(OUT, f'Equip_{kind}_{g}_v{n}.png')
                if not os.path.exists(p): continue
                im = Image.open(p).convert('RGBA'); im = im.resize((im.width * K, im.height * K), Image.NEAREST)
                bg = Image.new('RGBA', (cs - 6, cs - 6), (52, 52, 68, 255)); bg.alpha_composite(im, ((bg.width - im.width) // 2, (bg.height - im.height) // 2))
                c.paste(bg.convert('RGB'), (150 + cs + 20 + j * (N * cs + 20) + (n - 1) * cs, y))
    p = os.path.join(OUT, '_미리보기.png'); c.save(p); print(p)


if __name__ == '__main__':
    preview() if '--preview' in sys.argv else main()

"""PixelLab 으로 유물·장비 아이콘을 처음부터 새로 그리기 (2026-12-10, 사용자: "이름하고 등급만 주고 아예 처음부터").
기존 그림은 참고로 넣지 않는다. create-1-direction-object 한 번에 서로 다른 아이콘 16개(같은 시트라 그림체가 맞음), 10회.

  python pixellab_icons.py            -> 유물 53 + 장비 30, 아이콘마다 후보 2장 (약 110회)
  python pixellab_icons.py --dry      -> 묶음·설명만 출력
결과: 바탕화면\\픽셀랩 용사\\아이콘\\<key>_v<n>.png + _미리보기.png (기존 그림 | 새 후보)
게임 폴더는 건드리지 않는다. 중간에 꺼져도 다시 실행하면 state.json 보고 이어서 한다.
"""
import json, os, sys, time, urllib.request
import pixellab_hero as H

GAME = '--style' in sys.argv   # 게임 도트(PropsHQ)를 그림체 참고로 넣기 (사용자 12-10 "우리 외형에 맞게")
OUT = os.path.join(H.OUT, '아이콘_게임풍' if GAME else '아이콘')
STYLE_REFS = ['Key', 'Bomb', 'Lich_Jar', 'Spirit_Candle', 'Torch', 'Event_TreasureChest', 'Puzzle_Gem_Ruby', 'Glow_Mushroom']  # 전부 52x52
ONLY = next((a.split('=', 1)[1].split(',') for a in sys.argv if a.startswith('--only=')), None)
RES = os.path.normpath(os.path.join(H.ROOT, '..', '..', 'Assets', 'Resources'))
VARIANTS = int(next((a.split('=')[1] for a in sys.argv if a.startswith('--variants=')), 2))
STYLE = 'single game item icon, centered, no background, no text, bold dark outline, clean readable pixel art'

# 유물: (키, 한국어 이름, 영어 이름, 등급) - 등급 = 유물 종류(보스 전용/일반/히든/무한 모드)
RELICS = [
    ('ChargeHorn', '돌진의 뿔', 'charging horn', 'boss relic'),
    ('EarthHammer', '대지의 망치', 'earth hammer', 'boss relic'),
    ('CrossCrest', '십자 문장', 'cross crest emblem', 'boss relic'),
    ('PhantomBanner', '미끼 허수아비', 'decoy scarecrow', 'boss relic'),
    ('PulseCore', '파동의 핵', 'pulse core orb', 'boss relic'),
    ('SniperEye', '저격수의 조준경', "sniper's scope", 'boss relic'),
    ('PiercingSeal', '관통의 창날', 'piercing spearhead', 'boss relic'),
    ('TyrantPlate', '폭군의 쇠군화', "tyrant's iron boots", 'boss relic'),
    ('Executioner', '추수의 낫', 'harvest scythe', 'boss relic'),
    ('CrownOfEnd', '종언의 왕관', 'crown of the end', 'boss relic'),
    ('BloodPact', '피의 계약서', 'blood contract scroll', 'relic'),
    ('ChainBlast', '연쇄 뇌관', 'chain detonator', 'relic'),
    ('SecondWind', '불사조 깃털', 'phoenix feather', 'relic'),
    ('TreasureHunter', '오래된 보물지도', 'old treasure map', 'relic'),
    ('SpinningBlade', '회전 칼날', 'spinning blade', 'relic'),
    ('HunterEye', '길잡이 등불', 'guiding lantern', 'relic'),
    ('Greed', '저주받은 금화', 'cursed gold coin', 'relic'),
    ('Gale', '질풍 장화', 'gale boots', 'relic'),
    ('RegenMoss', '재생의 이끼', 'regeneration moss', 'relic'),
    ('IronSkin', '철의 피부', 'skin of the forearm turned into riveted iron plates', 'relic'),
    ('Berserker', '광전사의 가면', "berserker's mask", 'relic'),
    ('FirstStrike', '기습 단검', 'ambush dagger', 'relic'),
    ('KnightMemory', '기사의 기억', "knight's memory", 'hidden relic'),
    ('ShadowStep', '그림자 망토', 'shadow cloak', 'relic'),
    ('Whirlwind', '돌풍 부채', 'gust fan', 'relic'),
    ('StoppedWatch', '멈춘 회중시계', 'stopped pocket watch', 'relic'),
    ('RecurrenceMark', '윤회의 염주', 'prayer beads of rebirth', 'relic'),
    ('PuzzleGlove', '수수께끼 장갑', 'riddle glove', 'relic'),
    ('MerchantSeal', '단골 증표', "regular customer's token", 'relic'),
    ('ContractBrand', '거래자의 낙인', "dealer's brand", 'relic'),
    ('BloodHunter', '흡혈귀의 송곳니', 'vampire fang', 'relic'),
    ('EliteHunter', '현상금 수배서', 'bounty wanted poster', 'relic'),
    ('EchoBlade', '메아리 방울', 'echo bell', 'relic'),
    ('AlchemistPouch', '연금술사의 주머니', "alchemist's pouch", 'relic'),
    ('PowderMaster', '장인의 화약통', "master's powder keg", 'relic'),
    ('SnareHunter', '덫꾼의 올가미', "trapper's snare", 'relic'),
    ('EndlessHourglass', '무한의 모래시계', 'endless hourglass', 'endless relic'),
    ('GiantHeart', '거인의 심장', "giant's heart", 'endless relic'),
    ('CollectorBag', '수집가의 가방', "collector's bag", 'endless relic'),
    ('RelicCompass', '유물 나침반', 'relic compass', 'endless relic'),
    ('BloodCrown', '피의 왕관', 'crown made of dripping blood-red crystal, no gold', 'endless relic'),
    ('BossSlayer', '거인 사냥꾼의 증표', "giant slayer's token", 'endless relic'),
    ('GlassCannon', '유리 대포', 'glass cannon', 'endless relic'),
    ('TurtleShell', '거북 등딱지', 'turtle shell', 'endless relic'),
    ('BattleFever', '전투의 열기', 'battle fever', 'endless relic'),
    ('VictoryToast', '승리의 축배', 'victory toast goblet', 'endless relic'),
    ('ScholarQuill', '학자의 깃펜', "scholar's quill", 'endless relic'),
    ('LuckyClover', '네잎클로버', 'four-leaf clover', 'endless relic'),
    ('SoulSiphon', '영혼 흡수기', 'soul siphon, a glass vial sucking in swirling ghostly blue souls', 'endless relic'),
    ('SecondHeart', '두 번째 심장', 'second heart', 'endless relic'),
    ('Guillotine', '단두대 칼날', 'guillotine blade', 'endless relic'),
]
GRADES = [('Common', '일반'), ('Uncommon', '고급'), ('Rare', '희귀'), ('Epic', '영웅'), ('Legendary', '전설'),
          ('Mythic', '신화'), ('Ancient', '고대'), ('Transcendent', '초월'), ('Eternal', '영원'), ('Unknown', 'Unknown')]
KINDS = [('Weapon', '무기', 'sword'), ('Armor', '방어구', 'body armor'), ('Accessory', '장신구', 'accessory')]


def items():
    out = []
    for k, ko, en, g in RELICS:
        out.append(dict(key=f'Relic_{k}', ko=ko, group='relic', size=48,
                        desc=f'{en}, {g}', old=[os.path.join(RES, 'UIHQ', 'Relics', f'Relic_{k}.png'), os.path.join(RES, 'UI', 'Relics', f'Relic_{k}.png')]))
    for kk, kko, ken in KINDS:
        for g, gko in GRADES:
            out.append(dict(key=f'Equip_{kk}_{g}', ko=f'{kko} {gko}', group='equip', size=64,
                            desc=f'{g.lower()} grade {ken}', old=[os.path.join(RES, 'UIHQ', 'Gacha', f'Equip_{kk}_{g}.png')]))
    return out


def main():
    dry = '--dry' in sys.argv
    os.makedirs(OUT, exist_ok=True)
    sp = os.path.join(OUT, 'state.json'); st = json.load(open(sp, encoding='utf8')) if os.path.exists(sp) else {'batches': {}}
    save = lambda: json.dump(st, open(sp, 'w', encoding='utf8'), ensure_ascii=False, indent=1)
    its = items(); batches = []
    for grp, size in (('relic', 48), ('equip', 64)):
        lst = [i for i in its if i['group'] == grp]
        slots = [(i, v) for v in range(1, VARIANTS + 1) for i in lst]   # 후보 1을 다 돈 뒤 후보 2 (같은 시트에 같은 아이콘 두 번 안 넣음)
        if len(slots) % 16:   # 마지막 묶음 빈칸(값은 같음)은 약했던 것부터 후보 하나 더
            pri = ['Relic_IronSkin', 'Relic_SoulSiphon', 'Relic_BloodCrown', 'Relic_CrownOfEnd']
            extra = sorted(lst, key=lambda i: (i['key'] not in pri, pri.index(i['key']) if i['key'] in pri else 0))
            slots += [(i, VARIANTS + 1) for i in extra[:16 - len(slots) % 16]]
        for b in range(0, len(slots), 16): batches.append((f'{grp}{b // 16:02d}', size, slots[b:b + 16]))
    print(f'아이콘 {len(its)}개 x 후보 {VARIANTS} = 묶음 {len(batches)}번, 약 {len(batches) * 10}회')
    if dry:
        for name, size, sl in batches: print(name, size, [f"{i['key']}#{v}" for i, v in sl][:4], '...')
        return
    cl = H.Client(H.token(), print); pending = {}
    for name, size, sl in batches:
        b = st['batches'].get(name)
        if b and b.get('done'): continue
        if ONLY and name not in ONLY: continue
        if not b:
            descs = [f"{i['desc']}. {STYLE}" for i, _ in sl]
            body = {'description': f'fantasy RPG item icons. {STYLE}', 'view': 'top-down', 'item_descriptions': descs}
            if GAME:
                import base64
                body['style_images'] = [{'type': 'base64', 'base64': base64.b64encode(open(os.path.join(RES, 'Sprites', 'PropsHQ', n + '.png'), 'rb').read()).decode(), 'format': 'png'} for n in STYLE_REFS]
            else: body['size'] = size
            r = cl.req('POST', '/create-1-direction-object', submit=True, body=body)
            b = st['batches'][name] = {'object_id': r['object_id'], 'slots': [f"{i['key']}_v{v}" for i, v in sl]}; save()
            print(f'요청 {name}: {len(sl)}개 -> {r["object_id"]}', flush=True)
        pending[name] = b
        while len(pending) >= 4: poll(cl, pending, st, save)
    while pending: poll(cl, pending, st, save)
    preview(its)


def poll(cl, pending, st, save):
    time.sleep(10)
    for name in list(pending):
        b = pending[name]; o = cl.req('GET', f'/objects/{b["object_id"]}'); s = o.get('status')
        if s in ('review', 'completed'):
            urls = o.get('frame_urls') or ([o['rotation_urls'].get('south')] if o.get('rotation_urls') else [])
            for slot, u in zip(b['slots'], urls):
                if u: open(os.path.join(OUT, slot + '.png'), 'wb').write(urllib.request.urlopen(urllib.request.Request(u, headers={'User-Agent': 'Mozilla/5.0'}), timeout=60).read())
            b['done'] = True; b['got'] = len(urls); save(); pending.pop(name); print(f'  {name} 받음 {len(urls)}장', flush=True)
        elif s == 'failed':
            print(f'  {name} 실패: {o}'); b['done'] = True; b['failed'] = True; save(); pending.pop(name)


def preview(its):
    from PIL import Image, ImageDraw, ImageFont
    F = ImageFont.truetype('C:/Windows/Fonts/malgunbd.ttf', 18); K = 3
    for grp in ('relic', 'equip'):
        lst = [i for i in its if i['group'] == grp]; cs = i_size = 64 * K + 8; per = 3
        W = (200 + cs * (1 + VARIANTS)) * per; rows = (len(lst) + per - 1) // per
        c = Image.new('RGB', (W, rows * (cs + 6) + 10), (52, 52, 68)); d = ImageDraw.Draw(c)
        for n, it in enumerate(lst):
            x0 = (n % per) * (200 + cs * (1 + VARIANTS)); y0 = 5 + (n // per) * (cs + 6)
            d.text((x0 + 8, y0 + cs // 2), it['ko'], fill='white', font=F, anchor='lm')
            olds = [p for p in it['old'] if os.path.exists(p)]
            files = [olds[0] if olds else None] + [os.path.join(OUT, f"{it['key']}_v{v}.png") for v in range(1, VARIANTS + 1)]
            for j, f in enumerate(files):
                bg = Image.new('RGBA', (cs - 8, cs - 8), (90, 70, 70, 255) if j == 0 else (52, 52, 68, 255))
                if f and os.path.exists(f):
                    im = Image.open(f).convert('RGBA'); k = max(1, (cs - 8) // max(im.size)); im = im.resize((im.width * k, im.height * k), Image.NEAREST)
                    bg.alpha_composite(im, ((bg.width - im.width) // 2, (bg.height - im.height) // 2))
                c.paste(bg.convert('RGB'), (x0 + 200 + j * cs, y0))
        p = os.path.join(OUT, f'_미리보기_{"유물" if grp == "relic" else "장비"}.png'); c.save(p); print(p)


if __name__ == '__main__':
    if '--preview' in sys.argv: preview(items())
    else: main()

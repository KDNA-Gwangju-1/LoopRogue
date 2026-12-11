"""PixelLab 으로 스킬·특성·아이템 아이콘 새로 그리기 (2026-12-11, 사용자: "스킬아이콘 특성에 들어가는 아이콘 등등 새로뽑자").
12-10 유물(게임에 들어간 '게임풍' 52px)과 같은 방식: create-1-direction-object 한 번에 서로 다른 아이콘 16개, PropsHQ 도트를 그림체 참고로.

  python pixellab_skill_icons.py          -> 스킬 11 + 특성 24 + 아이템 15, 후보 2장씩 (약 70회)
  python pixellab_skill_icons.py --dry    -> 묶음만 출력
  python pixellab_skill_icons.py --preview
결과: 바탕화면\\픽셀랩 용사\\아이콘_스킬특성\\<key>_v<n>.png + _미리보기_*.png (기존 그림 | 새 후보)
게임 폴더는 건드리지 않는다. 특성 잠긴 칸(_Off)은 고른 그림에서 코드로 만든다(채도 반, 조금 어둡게 - 지금 _Off 와 같은 느낌).
"""
import base64, json, os, sys, time
import pixellab_hero as H
import pixellab_icons as P

OUT = os.path.join(H.OUT, '아이콘_스킬특성')
RES = P.RES
VARIANTS = 2
STYLE = P.STYLE
DASH, SPIN, EXPL, TRADE = 'sky blue and white', 'orange and red', 'green', 'copper and gold'

SKILLS = [
    ('Skill_Dash', '대시', f'dash skill icon: a sword thrusting forward with long speed lines and a forward arrow, {DASH}'),
    ('Skill_DashReturn', '되돌아오기', f'return skill icon: a curved u-turn arrow coming back to a glowing footprint, {DASH}'),
    ('Skill_Spin', '회전 베기', f'spin slash skill icon: a sword sweeping in a full circular arc of wind, {SPIN}'),
    ('Skill_Endless_ChainLightning', '번개 사슬', 'chain lightning spell icon: a jagged yellow lightning bolt bouncing between three points'),
    ('Skill_Endless_FlameRing', '화염 고리', 'flame ring spell icon: a ring of roaring orange fire'),
    ('Skill_Endless_FrostNova', '서리 폭발', 'frost nova spell icon: an icy blue crystal burst exploding outward'),
    ('Skill_Endless_HealingLight', '치유의 빛', 'healing light spell icon: soft golden light pouring down on a green cross'),
    ('Skill_Endless_HolyShield', '성스러운 방패', 'holy shield spell icon: a glowing white and gold shield with a halo'),
    ('Skill_Endless_Execute', '처형', 'execute skill icon: a heavy executioner axe blade with a red slash'),
    ('Skill_Endless_Meteor', '유성 낙하', 'meteor spell icon: a flaming rock falling from the sky with a fiery tail'),
    ('Skill_Endless_BloodMist', '피의 안개', 'blood mist spell icon: swirling dark red mist with blood drops'),
]
TRAITS = [
    ('DashClone', '분신 대시', f'two ghostly afterimage clones dashing diagonally, {DASH}'),
    ('DashReturn', '되돌아오기', f'a u-turn arrow returning to its starting point, {DASH}'),
    ('DashChain', '연속 대시', f'three chained forward arrows in a row, {DASH}'),
    ('DashWave', '대시 파동', f'a wide shockwave trailing behind a forward dash, {DASH}'),
    ('DashMark', '표식 폭발', f'a target mark with three stacked notches bursting, {DASH}'),
    ('SpinHold', '삼연 회전', f'three spinning blade arcs stacked together, {SPIN}'),
    ('SpinFree', '회전 중 행동', f'a walking boot surrounded by a spinning blade ring, {SPIN}'),
    ('SpinLong', '긴 회전', f'a long spiral swirl with an hourglass, {SPIN}'),
    ('SpinGuard', '칼날 방패', f'a round shield made of spinning blades deflecting an arrow, {SPIN}'),
    ('SpinStorm', '끝없는 회전', f'an endless whirlwind tornado of blades, {SPIN}'),
    ('ExploreVision', '넓은 시야', f'a wide open eye with light rays, {EXPL}'),
    ('ExploreExit', '길잡이', f'a signpost arrow pointing at an exit door, {EXPL}'),
    ('ExploreChest', '보물 감각', f'a sparkling treasure chest with a nose sniffing, {EXPL}'),
    ('ExplorePuzzle', '퍼즐 달인', f'a jigsaw puzzle piece with a star, {EXPL}'),
    ('ExploreFind', '노다지', f'a pickaxe striking a big gold nugget, {EXPL}'),
    ('TradeMerchant', '흥정', f'a handshake over a price tag, {TRADE}'),
    ('TradeShop', '단골', f'a small shop sign with a heart, {TRADE}'),
    ('TradeGold', '큰손', f'a big hand holding a heap of gold coins, {TRADE}'),
    ('TradeInsurance', '보험', f'a sealed contract scroll with a shield stamp, {TRADE}'),
    ('TradeLuck', '행운의 손님', f'a hooded traveling merchant silhouette with a four-leaf clover, {TRADE}'),
]
BRANCHES = [('TraitBranch_0', '갈래: 대시', f'emblem of speed: a winged boot, {DASH}'),
            ('TraitBranch_1', '갈래: 회전', f'emblem of whirlwind: a spinning blade, {SPIN}'),
            ('TraitBranch_2', '갈래: 탐색', f'emblem of exploration: a compass, {EXPL}'),
            ('TraitBranch_3', '갈래: 상인', f'emblem of trade: balance scales with a coin, {TRADE}')]
ITEMS = [
    ('Item_Torch', '횃불', 'a burning wooden torch'), ('Item_Bomb', '폭탄', 'a round black bomb with a lit fuse'),
    ('Item_Decoy', '미끼', 'a straw scarecrow decoy'), ('Item_Smoke', '연막탄', 'a smoke bomb puffing grey smoke'),
    ('Item_Cleanse', '정화제', 'a small vial of clear blue cleansing liquid with bubbles'),
    ('Item_Flash', '섬광탄', 'a flash grenade bursting with blinding white light'),
    ('Item_Trap', '덫', 'an open iron bear trap'), ('Item_Reflect', '반사 부적', 'a mirror talisman charm with a reflecting arrow'),
    ('Item_Weakness', '약점 표식', 'a red crosshair weak point mark'), ('Item_Barrier', '방벽', 'a glowing magic barrier dome'),
    ('Potion_Attack', '공격 영약', 'a potion bottle with red liquid and a sword symbol'),
    ('Potion_Critical', '치명 영약', 'a potion bottle with yellow liquid and a lightning star symbol'),
    ('Potion_Health', '체력 영약', 'a potion bottle with green liquid and a heart symbol'),
    ('ManaStone', '마석', 'a glowing purple mana crystal stone'), ('Bag', '가방', 'a brown leather adventurer bag'),
]


def items():
    out = []
    for k, ko, d in SKILLS: out.append(dict(key=k, ko=ko, group='skill', desc=d, old=[os.path.join(RES, 'UIHQ', 'Icons', k + '.png'), os.path.join(RES, 'UI', 'Icons', k + '.png')]))
    for k, ko, d in TRAITS: out.append(dict(key='Trait_' + k, ko=ko, group='trait', desc=f'passive trait icon: {d}', old=[os.path.join(RES, 'UIHQ', 'Icons', f'Trait_{k}.png')]))
    for k, ko, d in BRANCHES: out.append(dict(key=k, ko=ko, group='trait', desc=d, old=[os.path.join(RES, 'UIHQ', 'Icons', k + '.png')]))
    for k, ko, d in ITEMS: out.append(dict(key=k, ko=ko, group='item', desc=d, old=[os.path.join(RES, 'UIHQ', 'Icons', k + '.png')]))
    return out


def main():
    dry = '--dry' in sys.argv
    os.makedirs(OUT, exist_ok=True)
    sp = os.path.join(OUT, 'state.json'); st = json.load(open(sp, encoding='utf8')) if os.path.exists(sp) else {'batches': {}}
    save = lambda: json.dump(st, open(sp, 'w', encoding='utf8'), ensure_ascii=False, indent=1)
    its = items()
    slots = [(i, v) for v in range(1, VARIANTS + 1) for i in its]
    if len(slots) % 16: slots += [(i, VARIANTS + 1) for i in its[:16 - len(slots) % 16]]
    batches = [(f'b{b // 16:02d}', slots[b:b + 16]) for b in range(0, len(slots), 16)]
    print(f'아이콘 {len(its)}개 x 후보 {VARIANTS} = 묶음 {len(batches)}번, 약 {len(batches) * 10}회')
    if dry:
        for name, sl in batches: print(name, [f"{i['key']}#{v}" for i, v in sl][:4], '...')
        return
    P.OUT = OUT; cl = H.Client(H.token(), print); pending = {}
    refs = [{'type': 'base64', 'base64': base64.b64encode(open(os.path.join(RES, 'Sprites', 'PropsHQ', n + '.png'), 'rb').read()).decode(), 'format': 'png'} for n in P.STYLE_REFS]
    for name, sl in batches:
        b = st['batches'].get(name)
        if b and b.get('done'): continue
        if not b:
            body = {'description': f'fantasy RPG skill and item icons. {STYLE}', 'view': 'top-down',
                    'item_descriptions': [f"{i['desc']}. {STYLE}" for i, _ in sl], 'style_images': refs}
            r = cl.req('POST', '/create-1-direction-object', submit=True, body=body)
            b = st['batches'][name] = {'object_id': r['object_id'], 'slots': [f"{i['key']}_v{v}" for i, v in sl]}; save()
            print(f'요청 {name}: {len(sl)}개 -> {r["object_id"]}', flush=True)
        pending[name] = b
        while len(pending) >= 4: P.poll(cl, pending, st, save)
    while pending: P.poll(cl, pending, st, save)
    preview(its)


def preview(its):
    P.OUT, P.VARIANTS = OUT, VARIANTS
    from PIL import Image, ImageDraw, ImageFont
    F = ImageFont.truetype('C:/Windows/Fonts/malgunbd.ttf', 18); K = 3; cs = 64 * K + 8; per = 3
    for grp, label in (('skill', '스킬'), ('trait', '특성'), ('item', '아이템')):
        lst = [i for i in its if i['group'] == grp]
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
        p = os.path.join(OUT, f'_미리보기_{label}.png'); c.save(p); print(p)


if __name__ == '__main__':
    if '--preview' in sys.argv: preview(items())
    else: main()

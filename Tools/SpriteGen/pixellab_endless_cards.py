"""PixelLab 으로 무한 모드 카드 그림 20장 (2026-12-11, 사용자: "카드 20장은 픽셀랩으로 돌리자").
지금 UI/Cards/Card_Endless_* 는 도형으로 그린 16px 임시 그림이고 고퀄(UIHQ/Cards)이 없다.
UIHQ/Cards 의 고퀄 카드(32px)를 그림체 참고로 넣으면 결과도 32px, 한 번(10회)에 64칸 -> 20장 x 후보 3 = 60칸 + 4칸 덤.

  python pixellab_endless_cards.py           -> 생성 + 미리보기
  python pixellab_endless_cards.py --preview
결과: 바탕화면\\픽셀랩 용사\\카드_무한\\<key>_v<n>.png + _미리보기.png (지금 그림 | 후보들). 게임 폴더는 안 건드림.
"""
import base64, json, os, sys
import pixellab_hero as H
import pixellab_icons as P

OUT = os.path.join(H.OUT, '카드_무한')
RES = P.RES
VARIANTS = 3
STYLE = 'single game card icon, centered, no background, no text, bold dark outline, clean readable pixel art'
REFS = ['Card_AttackUp', 'Card_Vitality', 'Card_Lifesteal', 'Card_Defense', 'Card_Focus', 'Card_LuckyCoin', 'Card_Agility', 'Card_Ward']

CARDS = [
    ('Card_Endless_Tempered', '단련 (공격력)', 'a glowing sword blade on an anvil with orange sparks'),
    ('Card_Endless_Sturdy', '강건 (최대체력)', 'a thick steel breastplate with a red heart emblem'),
    ('Card_Endless_QuickHands', '재빠른 발 (대시)', 'a winged leather boot with sky blue speed lines'),
    ('Card_Endless_Vampiric', '흡혈 본능', 'a pair of white vampire fangs dripping a red blood drop'),
    ('Card_Endless_Bulwark', '철벽 (피해 감소)', 'a massive grey stone tower shield'),
    ('Card_Endless_KeenEye', '매의 눈 (치명타)', 'a sharp golden hawk eye with a red crosshair'),
    ('Card_Endless_TreasureSense', '보물 감각', 'a small wooden treasure chest sparkling with gold light'),
    ('Card_Endless_RelicSense', '유물 감각', 'an ancient purple relic amulet glowing with runes'),
    ('Card_Endless_Breather', '한숨 돌리기 (회복)', 'a steaming cup of green herbal tea with a small heart'),
    ('Card_Endless_Duelist', '결투가 (보스 피해)', 'two crossed rapiers over a small horned skull'),
    ('Card_Endless_Growth', '성장 (경험치)', 'a glowing green experience orb with an up arrow'),
    ('Card_Endless_Aegis', '수호막 (보호막)', 'a translucent light blue magic bubble shield'),
    ('Card_EndlessSkill_ChainLightning', '번개 사슬', 'a jagged yellow lightning bolt bouncing between three points'),
    ('Card_EndlessSkill_FlameRing', '화염 고리', 'a ring of roaring orange fire'),
    ('Card_EndlessSkill_FrostNova', '서리 폭발', 'an icy blue crystal burst exploding outward'),
    ('Card_EndlessSkill_HealingLight', '치유의 빛', 'soft golden light pouring down on a green cross'),
    ('Card_EndlessSkill_HolyShield', '성스러운 방패', 'a glowing white and gold shield with a halo'),
    ('Card_EndlessSkill_Execute', '처형', 'a heavy executioner axe blade with a red slash'),
    ('Card_EndlessSkill_Meteor', '유성 낙하', 'a flaming rock falling from the sky with a fiery tail'),
    ('Card_EndlessSkill_BloodMist', '피의 안개', 'swirling dark red mist with blood drops'),
]
SHEET = 64


def main():
    os.makedirs(OUT, exist_ok=True)
    sp = os.path.join(OUT, 'state.json'); st = json.load(open(sp, encoding='utf8')) if os.path.exists(sp) else {'batches': {}}
    save = lambda: json.dump(st, open(sp, 'w', encoding='utf8'), ensure_ascii=False, indent=1)
    slots = [(c, v) for v in range(1, VARIANTS + 1) for c in CARDS]          # 후보 1을 다 돈 뒤 후보 2, 3
    slots += [(c, VARIANTS + 1) for c in CARDS[:SHEET - len(slots)]]         # 남는 칸은 앞에서부터 후보 하나 더
    P.OUT = OUT; cl = H.Client(H.token(), print); pending = {}
    b = st['batches'].get('all')
    if not b:
        refs = [{'type': 'base64', 'base64': base64.b64encode(open(os.path.join(RES, 'UIHQ', 'Cards', n + '.png'), 'rb').read()).decode(), 'format': 'png'} for n in REFS]
        body = {'description': f'fantasy RPG upgrade card icons. {STYLE}', 'view': 'top-down',
                'item_descriptions': [f'{d}. {STYLE}' for (_, _, d), _ in slots], 'style_images': refs}
        r = cl.req('POST', '/create-1-direction-object', submit=True, body=body)
        b = st['batches']['all'] = {'object_id': r['object_id'], 'slots': [f'{c[0]}_v{v}' for c, v in slots]}; save()
        print('요청:', len(slots), '칸 ->', r['object_id'], flush=True)
    if not b.get('done'):
        pending['all'] = b
        while pending: P.poll(cl, pending, st, save)
    preview()


def preview():
    from PIL import Image, ImageDraw, ImageFont
    F = ImageFont.truetype('C:/Windows/Fonts/malgunbd.ttf', 17); K = 4; cs = 32 * K + 10; per = 2; nv = VARIANTS + 1
    colw = 210 + cs * (1 + nv); rows = (len(CARDS) + per - 1) // per
    c = Image.new('RGB', (colw * per, rows * (cs + 6) + 10), (40, 40, 55)); d = ImageDraw.Draw(c)
    for n, (key, ko, _) in enumerate(CARDS):
        x0 = (n % per) * colw; y0 = 5 + (n // per) * (cs + 6)
        d.text((x0 + 8, y0 + cs // 2), ko, fill='white', font=F, anchor='lm')
        files = [os.path.join(RES, 'UI', 'Cards', key + '.png')] + [os.path.join(OUT, f'{key}_v{v}.png') for v in range(1, nv + 1)]
        for j, f in enumerate(files):
            bg = Image.new('RGBA', (cs - 10, cs - 10), (90, 60, 60, 255) if j == 0 else (40, 40, 55, 255))
            if os.path.exists(f):
                im = Image.open(f).convert('RGBA'); k = max(1, (cs - 10) // max(im.size)); im = im.resize((im.width * k, im.height * k), Image.NEAREST)
                bg.alpha_composite(im, ((bg.width - im.width) // 2, (bg.height - im.height) // 2))
            c.paste(bg.convert('RGB'), (x0 + 210 + j * cs, y0))
            if j and os.path.exists(f): d.text((x0 + 210 + j * cs + 4, y0 + 2), str(j), fill=(255, 220, 120), font=F)
    p = os.path.join(OUT, '_미리보기.png'); c.save(p); print(p)


if __name__ == '__main__':
    if '--preview' in sys.argv: preview()
    else: main()

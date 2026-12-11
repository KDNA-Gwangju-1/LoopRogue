"""PixelLab 도트 정리(correct-pixelart)로 지금 게임 용사 그림을 다듬기 (2026-12-10).
크기·모양은 그대로, 삐져나온 점·깨진 외곽선·흐린 픽셀만 정리. 한 장 0.1회.

  python pixellab_tidy.py test                    -> HeroHQ 8장 x 강도 0.1/0.3 시험 + 비교표
  python pixellab_tidy.py set HeroHQ 0.1          -> 세트 전체(png 전부) 강도 0.1
  python pixellab_tidy.py set all 0.1             -> HeroHQ~HeroHQ9 전부
결과: 바탕화면\\픽셀랩 용사\\다듬기\\<세트>\\s<강도>\\*.png  (게임 폴더는 안 건드림)
토큰: pixellab_hero.py 와 같은 %USERPROFILE%\\.pixellab_token
"""
import base64, glob, io, os, sys, time
from PIL import Image, ImageDraw, ImageFont
import pixellab_hero as H

OUT = os.path.join(H.OUT, '다듬기')
TEST = ['idle_south_0', 'idle_east_0', 'walk_south_2', 'walk_west_3', 'attack_south_3', 'attack_east_4', 'dash_east_3', 'spin_south_3']
BATCH = 8   # 한 요청에 같은 크기 여러 장


def tidy(cl, paths, strength, outdir):
    os.makedirs(outdir, exist_ok=True)
    todo = [p for p in paths if not os.path.exists(os.path.join(outdir, os.path.basename(p)))]
    for i in range(0, len(todo), BATCH):
        part = todo[i:i + BATCH]
        r = cl.req('POST', '/correct-pixelart', submit=True,
                   body={'images': [H.b64img(p) for p in part], 'strength': strength})
        if 'images' not in r:   # 비동기로 오면 기다림
            jid = r.get('background_job_id') or r.get('id')
            while True:
                j = cl.job(jid)
                if j.get('status') == 'completed': r = j.get('last_response') or {}; break
                if j.get('status') == 'failed': raise RuntimeError(f'실패: {j}')
                time.sleep(5)
        for p, im in zip(part, r['images']):
            open(os.path.join(outdir, os.path.basename(p)), 'wb').write(base64.b64decode(im['base64']))
        print(f'  s{strength} {i + len(part)}/{len(todo)}', flush=True)


def compare(name, names, strengths, K=6):
    F = ImageFont.truetype('C:/Windows/Fonts/malgunbd.ttf', 26)
    cols = [('원본', os.path.join(H.SPR, name))] + [(f'강도 {s}', os.path.join(OUT, name, f's{s}')) for s in strengths]
    cw = 64 * K + 10; c = Image.new('RGB', (cw * len(cols), 50 + cw * len(names)), (52, 52, 68)); d = ImageDraw.Draw(c)
    for j, (t, _) in enumerate(cols): d.text((j * cw + cw // 2, 25), t, fill='white', font=F, anchor='mm')
    for i, n in enumerate(names):
        for j, (_, folder) in enumerate(cols):
            im = Image.open(os.path.join(folder, n + '.png')).convert('RGBA'); im = im.resize((im.width * K, im.height * K), Image.NEAREST)
            bg = Image.new('RGBA', im.size, (52, 52, 68, 255)); bg.alpha_composite(im); c.paste(bg.convert('RGB'), (j * cw + 5, 50 + i * cw + 5))
    p = os.path.join(OUT, name, '_비교.png'); c.save(p); print(p); return p


def main():
    cl = H.Client(H.token(), print)
    if sys.argv[1:2] == ['test']:
        for s in (0.1, 0.3):
            tidy(cl, [os.path.join(H.SPR, 'HeroHQ', n + '.png') for n in TEST], s, os.path.join(OUT, 'HeroHQ', f's{s}'))
        compare('HeroHQ', TEST, (0.1, 0.3))
    elif sys.argv[1:2] == ['set']:
        names = [n for n in H.SETS] if sys.argv[2] == 'all' else [sys.argv[2]]; s = float(sys.argv[3])
        for n in names:
            ps = sorted(glob.glob(os.path.join(H.SPR, n, '*.png'))); print(f'[{n}] {len(ps)}장 강도 {s}')
            tidy(cl, ps, s, os.path.join(OUT, n, f's{s}'))
    else:
        print(__doc__)


if __name__ == '__main__':
    main()

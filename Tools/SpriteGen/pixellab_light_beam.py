"""거울 기사 방 빛줄기 고퀄(PropsHQ/Light_Beam_{0,1}, Light_Beam_Half_{0,1}, 52px) - PixelLab 후보 한 장에서 4장을 만든다 (2026-12-11).

- Light_Beam_0 = 후보 그대로(가로로 이어지는 한 칸), Light_Beam_1 = 반 칸(26px) 밀어 반짝이가 흐르게
- Light_Beam_Half_* = 가운데 -> 오른쪽 반 칸만(왼쪽 반은 투명). 게임이 돌려서 꺾이는 칸·조력자 칸에 씀

  python pixellab_light_beam.py <후보 폴더> --preview      -> beam_c*.png 전부 4장씩 + 게임처럼 깐 미리보기
  python pixellab_light_beam.py <후보 png> <출력 폴더>      -> 고른 후보로 4장 저장
"""
import glob, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont

C = 52


def seamless(a):
    """양 끝 투명 틈을 없앰: 빛줄기가 있는 가로 구간만 잘라 52px 를 꽉 채울 때까지 반복"""
    cols = np.where((a[..., 3] > 40).any(0))[0]
    if len(cols) == 0 or (cols.min() == 0 and cols.max() == C - 1):
        return a
    x0, x1 = cols.min() + 1, cols.max()          # 끝 1px 은 흐린 가장자리라 버림
    chunk = a[:, x0:x1]; reps = -(-C // chunk.shape[1]) + 1
    return np.concatenate([chunk] * reps, 1)[:, :C].copy()


def four(src):
    a = seamless(np.array(Image.open(src).convert('RGBA')))
    f1 = np.roll(a, C // 2, axis=1)
    half = lambda x: np.concatenate([np.zeros_like(x[:, :C // 2]), x[:, C // 2:]], 1)
    return {'Light_Beam_0': a, 'Light_Beam_1': f1, 'Light_Beam_Half_0': half(a), 'Light_Beam_Half_1': half(f1)}


def rot(im, ang):   # 게임과 같은 방향: 0 오른쪽, 90 위, 180 왼쪽, 270 아래
    return im.rotate(ang, expand=False)


def scene(fs, frame=0):
    """조력자(왼쪽) -> 오른쪽 3칸 -> 거울에서 위로 꺾여 2칸"""
    k = '01'[frame]; full = Image.fromarray(fs['Light_Beam_' + k]); half = Image.fromarray(fs['Light_Beam_Half_' + k])
    W, H = 6, 4; c = Image.new('RGBA', (W * C, H * C), (58, 52, 60, 255)); d = ImageDraw.Draw(c)
    for x in range(W):
        for y in range(H): d.rectangle([x * C, y * C, x * C + C - 1, y * C + C - 1], outline=(70, 64, 72))
    put = lambda im, x, y: c.alpha_composite(im, (x * C, y * C))
    put(half, 0, 3)                                   # 조력자 칸: 가운데 -> 오른쪽
    for x in (1, 2, 3): put(full, x, 3)
    put(rot(half, 180), 4, 3); put(rot(half, 90), 4, 3)  # 거울 칸: 들어온 쪽(왼쪽) 반 + 나가는 쪽(위) 반
    for y in (2, 1): put(rot(full, 90), 4, y)
    return c


if __name__ == '__main__':
    if '--preview' in sys.argv:
        folder = sys.argv[1]; fs = sorted(glob.glob(os.path.join(folder, 'beam_c*.png')), key=lambda p: int(p.split('_c')[-1][:-4]))
        tiles = []
        for p in fs:
            f = four(p); tiles.append((os.path.basename(p)[5:-4], scene(f, 0), scene(f, 1)))
        S = 1; w, h = tiles[0][1].size; cols = 2
        out = Image.new('RGB', (cols * (2 * w + 40), ((len(tiles) + cols - 1) // cols) * (h + 30)), (30, 28, 34)); d = ImageDraw.Draw(out)
        for n, (name, a, b) in enumerate(tiles):
            x0 = (n % cols) * (2 * w + 40); y0 = (n // cols) * (h + 30)
            out.paste(a.convert('RGB'), (x0, y0 + 20)); out.paste(b.convert('RGB'), (x0 + w + 10, y0 + 20))
            d.text((x0 + 4, y0 + 2), f'#{name[1:]}  (프레임0 | 프레임1)', fill='white', font=ImageFont.truetype('C:/Windows/Fonts/malgunbd.ttf', 14))
        p = os.path.join(folder, '_미리보기_빛줄기_게임처럼.png'); out.save(p); print(p)
    else:
        src, dst = sys.argv[1], sys.argv[2]; os.makedirs(dst, exist_ok=True)
        for name, a in four(src).items():
            Image.fromarray(a, 'RGBA').save(os.path.join(dst, name + '.png')); print(name)

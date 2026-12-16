"""색 벽화 퍼즐 정답 석판(Puzzle_ColorMural_{2,3,4}) 고퀄 - PixelLab 이 그린 빈 석판에 보석 홈 n x n 을 코드 위치에 정확히 찍는다 (2026-12-11).

게임(Puzzles.cs DrawMural)의 약속: 클래식 그림 가로 = 13n + 28 px, 홈 간격 13 px, 홈 격자 가운데 = (w/2, 10 + (h-10)/2).
고퀄 그림은 k = w / (13n + 28) 배로 그려서 간격 13k, 머리 10k 로 같은 약속을 따른다(화면 크기는 클래식과 같음).

  python pixellab_mural_slots.py <후보 png> <n> <출력 png> [--preview]
"""
import sys
import numpy as np
from PIL import Image


def slab_box(a):
    """석판 몸통(가로가 가장 넓은 줄들) - 위 해골 장식은 몸통에서 뺌"""
    al = a[..., 3] > 40
    rows = np.where(al.any(1))[0]; cols = np.where(al.any(0))[0]
    widths = al.sum(1)
    body = np.where(widths >= widths.max() * 0.8)[0]
    return cols.min(), rows.min(), cols.max() + 1, rows.max() + 1, body.min(), body.max() + 1


def build(src, n):
    a = np.array(Image.open(src).convert('RGBA'))
    x0, y0, x1, y1, by0, by1 = slab_box(a)
    a = a[y0:y1, x0:x1]; by0 -= y0; by1 -= y0
    # 게임 코드는 그림 1px = 1/32칸, 홈 간격 13px, 머리 10px 만 쓴다(석판 가로는 자유) -> k = 1 로 찍으면 코드 그대로
    w = a.shape[1]; k = 1.0
    # 몸통 안쪽 판 가운데(테두리 두께는 위아래 같다고 봄) = 몸통 세로 가운데
    cy = (by0 + by1) / 2
    top, bot = cy, a.shape[0] - cy                 # 가운데에서 위/아래 끝까지
    # 약속: 위 = 10k + (H-10k)/2, 아래 = (H-10k)/2  ->  위 - 아래 = 10k
    d = top - bot - 10 * k
    pad_top, pad_bot = (0, round(d)) if d > 0 else (round(-d), 0)
    H = a.shape[0] + pad_top + pad_bot
    out = np.zeros((H, w, 4), np.uint8); out[pad_top:pad_top + a.shape[0]] = a
    gx, gy = w / 2, 10 * k + (H - 10 * k) / 2
    s = max(6, round(10 * k)) | 0                    # 홈 한 변
    dark, rim, lit = (22, 20, 28, 255), (12, 10, 16, 255), (110, 104, 116, 255)
    centers = []
    for j in range(n):
        for i in range(n):
            cx = gx + (i - (n - 1) / 2) * 13 * k; cyy = gy + (j - (n - 1) / 2) * 13 * k
            l, t = round(cx - s / 2), round(cyy - s / 2)
            out[t:t + s, l:l + s] = dark
            out[t, l:l + s] = rim; out[t:t + s, l] = rim                # 위·왼쪽 그늘
            out[t + s - 1, l + 1:l + s] = lit; out[t + 1:t + s, l + s - 1] = lit   # 아래·오른쪽 빛
            centers.append((cx, cyy))
    return Image.fromarray(out, 'RGBA'), k, centers


def preview(img, k, centers, gem_paths):
    """게임처럼 보석(0.5칸 = 16k px)을 홈에 올려 본 그림"""
    p = img.copy(); g = round(16 * k)
    for n, (cx, cy) in enumerate(centers):
        gem = Image.open(gem_paths[n % len(gem_paths)]).convert('RGBA').resize((g, g), Image.NEAREST)
        p.alpha_composite(gem, (round(cx - g / 2), round(cy - g / 2)))
    return p


if __name__ == '__main__':
    src, n, dst = sys.argv[1], int(sys.argv[2]), sys.argv[3]
    img, k, centers = build(src, n)
    img.save(dst); print(dst, img.size, f'k={k:.3f}')
    if '--preview' in sys.argv:
        R = 'C:/Users/dignw/OneDrive/Documents/GitHub/LoopRogue/Assets/Resources/Sprites/PropsHQ/'
        gems = [R + f'Puzzle_Gem_{c}.png' for c in ('Ruby', 'Sapphire', 'Emerald', 'Topaz')]
        preview(img, k, centers, gems).save(dst[:-4] + '_보석.png')

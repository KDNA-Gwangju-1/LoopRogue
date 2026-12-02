# 11-07 영원(8)·Unknown(9) 고퀄 스킬 이펙트 가벼운 시안: pixelfx 등급색 바탕(skill_low·skill_wave·skill_diag) + 등급 장식.
# 영원 = 금빛 시계(눈금 고리·바늘)·모래 알갱이·반짝임 / Unknown = 청록·분홍 색 갈라짐(RGB 어긋남)·가로 줄 밀림(글리치)·우주 마름모 별
import math, numpy as np
from PIL import Image
import skill_low as SL, skill_wave as SW, skill_diag as SD
CELL = SL.CELL
GOLD = (255, 214, 110); CREAM = (255, 246, 200); WHITE = (255, 255, 255); AMBER = (214, 150, 50)
CYAN = (90, 240, 226); PINK = (255, 70, 200); VIOLET = (150, 90, 255)


def px(a, x, y, c, al=255):
    x, y = int(round(x)), int(round(y))
    if 0 <= x < a.shape[1] and 0 <= y < a.shape[0]: a[y, x, :3] = c; a[y, x, 3] = max(a[y, x, 3], al)


def star4(a, x, y, s, c, core=WHITE):
    for d in range(1, s + 1):
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)): px(a, x + dx * d, y + dy * d, c)
    px(a, x, y, core)


def diamond(a, x, y, r, c, fill=None):
    for dy in range(-r, r + 1):
        w = r - abs(dy)
        for dx in (-w, w): px(a, x + dx, y + dy, c)
        if fill is not None:
            for dx in range(-w + 1, w): px(a, x + dx, y + dy, fill)


# ---------------- 영원 ----------------
def clock_ring(a, cx, cy, R, sy, k, n_on=12, hand=None):
    """시계 눈금 고리: k = 0~1 밝기, n_on = 켜진 눈금 수(12시부터 시계방향)."""
    for i in range(12):
        if i >= n_on: break
        th = -math.pi / 2 + i / 12 * 2 * math.pi
        big = i % 3 == 0; L = 7 if big else 4
        for t in np.arange(0, L, 0.5):
            r = R - t
            px(a, cx + math.cos(th) * r, cy + math.sin(th) * r * sy, CREAM if (big and t < 3) else GOLD, int(255 * k))
        if big: star4(a, cx + math.cos(th) * (R + 5), cy + math.sin(th) * (R + 5) * sy, 2, GOLD)
    if hand is not None:                                     # 바늘(가운데 -> hand 각도)
        for t in np.arange(6, R - 9, 0.5):
            px(a, cx + math.cos(hand) * t, cy + math.sin(hand) * t * sy, CREAM if t < R * 0.6 else GOLD, int(255 * k))


def sand(a, rng, region, f, count=6, life=None):
    x0, y0, x1, y1 = region
    for _ in range(count):
        x, y = rng.uniform(x0, x1), rng.uniform(y0, y1)
        px(a, x, y, GOLD if rng.random() < .6 else CREAM); px(a, x, y + 1, AMBER, 180)


def eternal(frames, kind, meta):
    rng = np.random.default_rng(80); out = []
    W, Hh = frames[0].size
    for f, im in enumerate(frames):
        a = np.array(im).astype(float)
        if kind == "spin":
            cx, cy = meta; k = min(1, f / 4) * max(0, 1 - max(0, f - 12) / 8)
            if k > 0: clock_ring(a, cx, cy, 78, 0.82, k, n_on=min(12, f * 2 + 1), hand=-math.pi / 2 + min(1, f / 10) * 2 * math.pi)
            if f == 10:                                      # 12시 번쩍
                star4(a, cx, cy - 78 * 0.82 - 5, 6, CREAM)
        elif kind == "cross":
            cx, cy = meta; k = min(1, f / 4) * max(0, 1 - max(0, f - 14) / 8)
            if k > 0: clock_ring(a, cx, cy, 70, 0.82, k, n_on=min(12, f * 2 + 1), hand=-math.pi / 2 + min(1, f / 10) * 2 * math.pi)
            for ang in range(4):                             # 네 끝에 모래시계(작은 마름모 둘)
                kk = f - 6
                if 0 <= kk < 14:
                    ex = cx + [0, 1, 0, -1][ang] * 2 * CELL; ey = cy + [-1, 0, 1, 0][ang] * 2 * CELL
                    diamond(a, ex, ey - 4, 3, GOLD, CREAM if kk < 6 else None); diamond(a, ex, ey + 4, 3, GOLD, AMBER if kk >= 3 else None)
        if f > 2 and f < len(frames) - 2:
            sand(a, rng, (W * 0.15, Hh * 0.2, W * 0.85, Hh * 0.8), f, count=5 if kind != "dash" else 3)
            if f % 3 == 0: star4(a, rng.uniform(W * .15, W * .85), rng.uniform(Hh * .2, Hh * .8), 2, GOLD)
        out.append(Image.fromarray(a.clip(0, 255).astype(np.uint8)))
    return out


# ---------------- Unknown ----------------
def shift(m, d):
    o = np.zeros_like(m)
    if d > 0: o[:, d:] = m[:, :-d]
    elif d < 0: o[:, :d] = m[:, -d:]
    else: o[:] = m
    return o


def glitch(frames, kind, meta, strength=2):
    rng = np.random.default_rng(90); out = []
    W, Hh = frames[0].size
    for f, im in enumerate(frames):
        a = np.array(im).astype(float); al = a[..., 3] > 0
        can = np.zeros_like(a)
        sh = strength + (1 if f % 4 == 1 else 0)
        for dx, col in ((-sh, CYAN), (sh, PINK)):              # 색 갈라짐(바탕 모양을 청록·분홍으로 좌우 어긋나게 깔기)
            m = shift(al, dx)
            can[m, :3] = col; can[m, 3] = 200
        can[al] = a[al]
        if f % 3 == 1 and f < len(frames) - 2:                 # 가로 줄 밀림
            for _ in range(2):
                y = int(rng.integers(0, Hh - 6)); h = int(rng.integers(2, 6)); d = int(rng.integers(-6, 7))
                can[y:y + h] = shift(can[y:y + h], d)
        if 1 < f < len(frames) - 2:                            # 우주 마름모 별
            for _ in range(2 if kind == "dash" else 4):
                x, y = rng.uniform(W * .1, W * .9), rng.uniform(Hh * .15, Hh * .85)
                diamond(can, x, y, int(rng.integers(2, 4)), [CYAN, PINK, VIOLET][rng.integers(3)], WHITE if rng.random() < .3 else None)
        out.append(Image.fromarray(can.clip(0, 255).astype(np.uint8)))
    return out


def deco(g, frames, kind, meta=None):
    return eternal(frames, kind, meta) if g == 8 else glitch(frames, kind, meta)


def make(g):
    r = {}
    rf = SL.ring(g)                                          # 224판 가운데 = 용사
    big = []
    for f in rf:                                             # 시계 고리가 들어가게 판을 넓힘
        c = Image.new("RGBA", (256, 256)); c.alpha_composite(f, (16, 16)); big.append(c)
    big += [Image.new("RGBA", (256, 256)) for _ in range(max(0, 22 - len(big)))]
    r[f"hq_spin_g{g}"] = deco(g, big, "spin", (128, 128))
    cf = SL.cross(g); cf += [Image.new("RGBA", cf[0].size) for _ in range(max(0, 24 - len(cf)))]
    r[f"hq_spin_cross_g{g}"] = deco(g, cf, "cross", (cf[0].width // 2, cf[0].height // 2))
    for n in (1, 2, 3, 4):
        r[f"hq_dash_g{g}_{n}"] = deco(g, SL.dash(g, n), "dash")
        r[f"hq_dash_wave_g{g}_{n}"] = deco(g, SW.wave(g, n), "wave")
        r[f"hq_dash_diag_g{g}_{n}"] = deco(g, SD.low(g, n), "diag")
    return r


if __name__ == "__main__":
    import sys
    for g in [int(x) for x in (sys.argv[1:] or ["8", "9"])]:
        for k, v in make(g).items(): print(k, SL.save(v, k))

# 11-28 고대(6)·초월(7) 고퀄 스킬 이펙트 + 영원(8) 대시류: pixelfx 등급색 바탕(skill_low·wave·diag) + 등급 장식(skill_high 와 같은 틀)
# 고대 = 청록 룬 고리 + 금빛 고대 문자가 떠올라 사라짐 + 십자 끝에 고대 검이 내리꽂힘 / 초월 = 보라 차원 균열(검은 틈 + 밝은 테두리)과 별 조각
import math, numpy as np
from PIL import Image
import skill_low as SL, skill_wave as SW, skill_diag as SD, skill_high as HI
CELL = SL.CELL; px = HI.px; star4 = HI.star4
GLYPHS = ["..#..|.###.|#.#.#|..#..|..#..|.#.#.|#...#", "#...#|##.##|#.#.#|#...#|#.#.#|##.##|#...#", "###..|#..#.|###..|#.#..|#..#.|#...#|#...#",
          ".###.|#...#|..#..|.###.|..#..|#...#|.###.", "#.#.#|.###.|..#..|..#..|.###.|#.#.#|..#.."]
GOLD = (255, 220, 110); GD = (150, 110, 40); TEAL = (110, 230, 214); TEALD = (30, 130, 122); MINT = (220, 255, 250)
VOID = (14, 6, 30); VIO = (150, 92, 255); LIL = (214, 186, 255); MAG = (222, 90, 230)


def glyph(a, gx, gy, gi, al=255):
    for y, row in enumerate(GLYPHS[gi % 5].split("|")):
        for x, ch in enumerate(row):
            if ch == "#":
                px(a, gx + x + 1, gy + y + 1, GD, al); px(a, gx + x, gy + y, GOLD, al)


def rune_ring(a, cx, cy, R, sy, k, rot):
    for i in range(int(2 * math.pi * R)):
        th = i / R
        if (i // 3) % 4 == 3: continue                          # 점선
        px(a, cx + math.cos(th) * R, cy + math.sin(th) * R * sy, TEAL if i % 2 else TEALD, int(230 * k))
    for j in range(6):                                          # 고리 위 작은 룬 6개가 돈다
        th = rot + j * math.pi / 3
        glyph(a, cx + math.cos(th) * (R + 6) - 2, cy + math.sin(th) * (R + 6) * sy - 3, j, int(255 * k))


def sword(a, x, y, drop, al=255):
    """하늘에서 내리꽂히는 고대 검(청록 칼날, 금빛 코등이), (x, y) = 칼끝."""
    y = y - drop
    for t in range(26):
        w = 1 if t < 4 else 2
        for dx in range(-w + 1, w):
            px(a, x + dx, y - t, MINT if dx == 0 and t > 3 else TEAL, al)
        px(a, x - w, y - t, TEALD, al); px(a, x + w, y - t, TEALD, al)
    for dx in range(-6, 7): px(a, x + dx, y - 26, GOLD, al); px(a, x + dx, y - 27, GD, al)
    for t in range(28, 34): px(a, x, y - t, GD, al); px(a, x + 1, y - t, GOLD, al)


def ancient(frames, kind, meta):
    rng = np.random.default_rng(60); out = []; W, Hh = frames[0].size; risers = []
    for f, im in enumerate(frames):
        a = np.array(im).astype(float)
        if kind in ("spin", "cross"):
            cx, cy = meta; k = min(1, f / 3) * max(0, 1 - max(0, f - 13) / 7)
            if k > 0: rune_ring(a, cx, cy, 74 if kind == "spin" else 66, 0.82, k, f * 0.18)
            if kind == "cross":
                for d in range(4):
                    kk = f - 4
                    if 0 <= kk < 16:
                        ex = cx + [0, 1, 0, -1][d] * 2 * CELL; ey = cy + [-1, 0, 1, 0][d] * 2 * CELL + 10
                        sword(a, ex, ey, max(0, 40 - kk * 14), int(255 * max(0, 1 - max(0, kk - 10) / 6)))
                        if kk == 3: star4(a, ex, ey, 5, MINT)
        if 1 < f < len(frames) - 3 and f % 2 == 0:              # 금빛 고대 문자가 떠오름
            risers.append([rng.uniform(W * .15, W * .85 - 6), rng.uniform(Hh * .35, Hh * .8), int(rng.integers(5)), 0])
        for r in risers:
            if r[3] < 8: glyph(a, r[0], r[1] - r[3] * 1.5, r[2], int(255 * (1 - r[3] / 8)))
            r[3] += 1
        if f % 3 == 1 and f < len(frames) - 2: star4(a, rng.uniform(W * .1, W * .9), rng.uniform(Hh * .15, Hh * .85), 2, TEAL, MINT)
        out.append(Image.fromarray(a.clip(0, 255).astype(np.uint8)))
    return out


def rift(a, pts, k, f):
    """차원 균열: 검은 틈 + 보라 테두리 + 밝은 가장자리, k = 0~1 벌어짐."""
    for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
        n = int(max(abs(x1 - x0), abs(y1 - y0))) + 1
        for t in range(n):
            x = x0 + (x1 - x0) * t / n; y = y0 + (y1 - y0) * t / n
            w = max(0, k * 3.2 * math.sin(math.pi * (t / n * 0.6 + 0.2)))
            for dy in range(-int(w) - 2, int(w) + 3):
                d = abs(dy)
                col = VOID if d <= w - 1 else VIO if d <= w + 0.5 else LIL if d <= w + 1.5 else None
                if col: px(a, x, y + dy, col, 255 if col != LIL else 200)


def transcend(frames, kind, meta):
    rng = np.random.default_rng(70); out = []; W, Hh = frames[0].size; motes = []
    if kind in ("spin", "cross"):
        cx, cy = meta
        cracks = []
        for j in range(5 if kind == "spin" else 4):
            th = j * 2 * math.pi / (5 if kind == "spin" else 4) + (0.3 if kind == "spin" else 0)
            R0, R1 = (50, 86) if kind == "spin" else (30, 2 * CELL)
            pts = []
            for s in np.linspace(0, 1, 6):
                r = R0 + (R1 - R0) * s; jit = rng.uniform(-6, 6) if 0 < s < 1 else 0
                pts.append((cx + math.cos(th) * r - math.sin(th) * jit, cy + (math.sin(th) * r + math.cos(th) * jit) * 0.82))
            cracks.append(pts)
    else:
        pts = [(W * 0.12, Hh / 2)]
        for s in np.linspace(0.2, 0.88, 6): pts.append((W * s, Hh / 2 + rng.uniform(-7, 7)))
        cracks = [pts]
    for f, im in enumerate(frames):
        a = np.array(im).astype(float)
        k = min(1, f / 4) * max(0, 1 - max(0, f - 11) / 6)
        if k > 0:
            for c in cracks: rift(a, c, k, f)
            if f % 2 == 0:
                for _ in range(3):
                    c = cracks[rng.integers(len(cracks))]; p = c[rng.integers(len(c))]
                    motes.append([p[0], p[1], rng.uniform(-1.2, 1.2), rng.uniform(-1.6, -0.3), 7])
        for m in motes:
            if m[4] > 0:
                px(a, m[0], m[1], MAG if m[4] % 2 else LIL); m[0] += m[2]; m[1] += m[3]; m[4] -= 1
        if f % 3 == 2 and f < len(frames) - 2: star4(a, rng.uniform(W * .1, W * .9), rng.uniform(Hh * .15, Hh * .85), 2, VIO, (255, 240, 255))
        out.append(Image.fromarray(a.clip(0, 255).astype(np.uint8)))
    return out


def deco(g, frames, kind, meta=None):
    return {6: ancient, 7: transcend, 8: HI.eternal}[g](frames, kind, meta)


def make(g, dash_only=False):
    r = {}
    if not dash_only:
        big = []
        for f in SL.ring(g):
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
    for g in (6, 7, 8):
        for k, v in make(g, dash_only=g == 8).items(): print(k, SL.save(v, k))

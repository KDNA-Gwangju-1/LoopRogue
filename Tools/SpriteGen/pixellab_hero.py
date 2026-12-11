"""PixelLab 용사 일괄 생성 (2026-12-10).

한 번 실행하면 끝까지 혼자 돈다: 지금 고퀄 용사 그림(HeroHQ* 대기 앞/옆/뒤)을 PixelLab 캐릭터로 가져오고
(새로 그리지 않고 그대로 import, 0.25회), 동작 애니메이션을 전부 요청한 뒤 끝나면 ZIP으로 받아 풀어 둔다.
중간에 꺼져도 다시 실행하면 state.json 을 보고 끝난 건 건너뛰고 이어서 한다.

사용:
  1) https://www.pixellab.ai/account 에서 API 토큰 복사
  2) 토큰을 %USERPROFILE%\\.pixellab_token 파일에 한 줄로 저장 (또는 환경변수 PIXELLAB_TOKEN)
     ※ 저장소 안에 두지 말 것
  3) python pixellab_hero.py                 -> SETS 의 첫 세트(HeroHQ, 일반)만
     python pixellab_hero.py HeroHQ3 HeroHQ5  -> 고른 세트들
     python pixellab_hero.py all              -> SETS 전부
     python pixellab_hero.py --dry            -> 요청 내용·예상 사용량만 출력 (돈 안 씀)

결과: 바탕화면\\픽셀랩 용사\\<세트>\\ (zip, 압축 푼 폴더, log.txt, state.json)
게임에는 넣지 않는다 (칼 위치 weapon_anchor 는 새 그림에 맞춰 다시 만들어야 함).
"""
import base64, json, os, shutil, sys, time, zipfile, io, urllib.request, urllib.error

API = 'https://api.pixellab.ai/v2'
ROOT = os.path.dirname(os.path.abspath(__file__))
SPR = os.path.normpath(os.path.join(ROOT, '..', '..', 'Assets', 'Resources', 'Sprites'))
OUT = os.path.join(os.path.expanduser('~'), 'OneDrive', 'Desktop', '픽셀랩 용사')
if not os.path.isdir(os.path.dirname(OUT)): OUT = os.path.join(os.path.expanduser('~'), 'Desktop', '픽셀랩 용사')

# 세트 = 게임 스프라이트 폴더 (고퀄만! HeroBody* 는 클래식 저퀄이라 넣지 않음)
SETS = {
    'HeroHQ':  'chibi knight hero, spiky blonde hair, silver plate armor with blue tunic, red cape, brown boots',
    'HeroHQ1': 'chibi knight hero, spiky blonde hair, uncommon grade armor, red cape, brown boots',
    'HeroHQ2': 'chibi knight hero, spiky blonde hair, rare grade armor, red cape, brown boots',
    'HeroHQ3': 'chibi knight hero, spiky blonde hair, epic grade armor, red cape, brown boots',
    'HeroHQ4': 'chibi knight hero, spiky blonde hair, legendary golden armor, red cape, brown boots',
    'HeroHQ5': 'chibi knight hero, spiky blonde hair, mythic armor, red cape, brown boots',
    'HeroHQ6': 'chibi knight hero, spiky blonde hair, ancient armor, red cape, brown boots',
    'HeroHQ7': 'chibi knight hero, spiky blonde hair, transcendent purple armor, red cape, brown boots',
    'HeroHQ8': 'chibi knight hero, spiky blonde hair, eternal armor, red cape, brown boots',
    'HeroHQ9': 'chibi knight hero, spiky blonde hair, black cosmic galaxy armor with gold trim, red cape, brown boots',
}
DIRS4 = ['south', 'east', 'north', 'west']
# 12-10 v2: 대기·공격·대시·회전은 skeleton-v3 (동작 하나를 3D 뼈대로 만든 뒤 4방향을 같은 움직임으로 그림 -> 방향끼리 일관).
# v3(글만)는 방향마다 따로 상상해서 칼·반짝이를 지어냄. 문구에 'sword' 넣지 말 것 (넣으면 칼을 그림).
# skeleton-v3 = 방향당 2~4회(보통 3). 걷기는 v3 template_action 'walking' 이 잘 나와서 그대로(방향당 1회).
ANIMS = [
    dict(name='idle_sk',   dirs=DIRS4, mode='skeleton-v3', template='breathing-idle'),
    dict(name='walk',      dirs=DIRS4, mode='v3', template_action='walking'),
    dict(name='attack_sk', dirs=DIRS4, mode='skeleton-v3', frames=8,
         action='a quick one-handed overhead chop with the right arm: raise the right hand above the shoulder, swing it down diagonally across the body, then return to a ready stance. empty hands, no effects'),
    dict(name='dash_sk',   dirs=DIRS4, mode='skeleton-v3', frames=8,
         action='a fast forward dash: crouch slightly, burst forward low with the upper body leaning far forward and arms back, then stop and stand up straight'),
    dict(name='spin_sk',   dirs=['south'], mode='skeleton-v3', frames=8,
         action='spinning once in place: a full 360 degree turn on the spot with the right arm stretched straight out to the side, ending facing forward. empty hands, no effects'),
]
COST = {'v3': 1, 'skeleton-v3': 3}
MAX_PENDING = 8          # 계정 동시 작업 한도 10 (MCP 와 같이 씀) -> 여유 2
SUBMIT_GAP = 2.5         # 요청 사이 최소 간격(초), 서버 쿨다운 회피
POLL = 10


def token():
    t = os.environ.get('PIXELLAB_TOKEN')
    p = os.path.join(os.path.expanduser('~'), '.pixellab_token')
    if not t and os.path.exists(p): t = open(p, encoding='utf8').read().strip()
    if not t: sys.exit(f'API 토큰이 없어요: {p} 에 저장하거나 PIXELLAB_TOKEN 환경변수를 설정하세요.')
    return t


class Client:
    def __init__(self, tok, log):
        self.h = {'Authorization': f'Bearer {tok}', 'Content-Type': 'application/json'}; self.log = log; self.last = 0

    def req(self, method, path, body=None, raw=False, submit=False):
        for attempt in range(8):
            if submit:
                w = SUBMIT_GAP - (time.time() - self.last)
                if w > 0: time.sleep(w)
                self.last = time.time()
            data = json.dumps(body).encode() if body is not None else None
            r = urllib.request.Request(API + path, data=data, method=method, headers=self.h)
            try:
                with urllib.request.urlopen(r, timeout=120) as f:
                    b = f.read(); return b if raw else json.loads(b or b'{}')
            except urllib.error.HTTPError as e:
                msg = e.read().decode('utf8', 'replace')[:400]
                if e.code in (429, 500, 502, 503, 504):
                    wait = min(300, 15 * (attempt + 1)); self.log(f'  {method} {path} -> {e.code}, {wait}초 뒤 다시 ({msg[:120]})'); time.sleep(wait); continue
                raise RuntimeError(f'{method} {path} -> {e.code}: {msg}')
            except (urllib.error.URLError, TimeoutError) as e:
                wait = 20 * (attempt + 1); self.log(f'  {method} {path} 연결 오류 {e}, {wait}초 뒤 다시'); time.sleep(wait)
        raise RuntimeError(f'{method} {path}: 계속 실패')

    def job(self, jid):
        return self.req('GET', f'/background-jobs/{jid}')


def b64img(path):
    return {'type': 'base64', 'base64': base64.b64encode(open(path, 'rb').read()).decode(), 'format': 'png'}


def run_set(cl, name, desc, dry):
    od = os.path.join(OUT, name); os.makedirs(od, exist_ok=True)
    sp = os.path.join(od, 'state.json'); st = json.load(open(sp, encoding='utf8')) if os.path.exists(sp) else {}
    save = lambda: json.dump(st, open(sp, 'w', encoding='utf8'), ensure_ascii=False, indent=1)
    logf = open(os.path.join(od, 'log.txt'), 'a', encoding='utf8')
    def log(s):
        line = time.strftime('%H:%M:%S ') + f'[{name}] ' + s; print(line, flush=True); logf.write(line + '\n'); logf.flush()
    cl.log = log
    src = os.path.join(SPR, name)
    imgs = {d: os.path.join(src, f'idle_{d}_0.png') for d in DIRS4}
    for d, p in imgs.items():
        if not os.path.exists(p): raise SystemExit(f'{p} 없음')
    cost = 0.25 + sum(len(a['dirs']) * COST[a['mode']] for a in ANIMS)
    log(f'시작: 기준 그림 {src}\\idle_*_0.png, 동작 {[a["name"] for a in ANIMS]}, 예상 약 {cost}회')
    if dry: return cost

    # 1) 캐릭터: 지금 4방향 그림을 그대로 가져오기 (생성 없음)
    if 'character_id' not in st:
        r = cl.req('POST', '/create-character-v3', submit=True, body={
            'description': desc, 'name': f'LoopRogue {name}', 'reference_image': b64img(imgs['south']),
            'direction_images': {d: b64img(imgs[d]) for d in ('east', 'north', 'west')},
            'n_directions': 4, 'view': 'low top-down', 'template_id': 'mannequin'})
        st['character_id'] = r['character_id']; st['char_job'] = r.get('background_job_id'); save()
        log(f'캐릭터 만듦 {st["character_id"]}')
    cid = st['character_id']
    while True:
        c = cl.req('GET', f'/characters/{cid}')
        if c.get('status') == 'completed': break
        if c.get('status') == 'failed': raise RuntimeError('캐릭터 생성 실패')
        time.sleep(POLL)
    log('캐릭터 준비 끝')
    keep = {a['name'] for a in ANIMS}
    for g in c.get('animations') or []:
        nm = g.get('display_name') or g.get('animation_type'); gid = g.get('animation_group_id')
        if nm not in keep and gid:
            cl.req('DELETE', f'/characters/{cid}/animations/{gid}', raw=True); log(f'예전 동작 지움: {nm}')
    st.setdefault('anims', {})
    for k in [k for k in st['anims'] if k not in keep]: st['anims'].pop(k)
    save()

    # 2) 동작 요청 (방향마다 작업 1개). 대기 중 작업이 MAX_PENDING 넘지 않게
    st.setdefault('anims', {}); pending = {}
    for a in st['anims'].values():
        for jid in a.get('jobs', []):
            if a.get('done', {}).get(jid) is None: pending[jid] = a
    def poll_once():
        for jid in list(pending):
            j = cl.job(jid); s = j.get('status')
            if s in ('completed', 'failed'):
                a = pending.pop(jid); a.setdefault('done', {})[jid] = s; save()
                log(f'  {a["name"]} 작업 {jid[:8]} {s}' + ('' if s == 'completed' else f' : {str(j.get("last_response"))[:200]}'))
    for a in ANIMS:
        if a['name'] in st['anims'] and st['anims'][a['name']].get('jobs'): continue
        while len(pending) + len(a['dirs']) > MAX_PENDING:
            time.sleep(POLL); poll_once()
        body = {'character_id': cid, 'animation_name': a['name'], 'mode': a['mode'], 'directions': a['dirs']}
        if a.get('template_action'): body['template_action'] = a['template_action']
        elif a.get('template'): body['template_animation_id'] = a['template']
        elif a['mode'] == 'skeleton-v3': body.update(action_description=a['action'], frame_count=a['frames'])
        else: body.update(action_description=a['action'], frame_count=a['frames'], keep_first_frame=False)
        r = cl.req('POST', '/animate-character', submit=True, body=body)
        rec = {'name': a['name'], 'jobs': r.get('background_job_ids', []), 'dirs': r.get('directions', a['dirs']),
               'group': r.get('animation_group_id'), 'done': {}}
        st['anims'][a['name']] = rec; save()
        for jid in rec['jobs']: pending[jid] = rec
        log(f'요청: {a["name"]} {rec["dirs"]} 작업 {len(rec["jobs"])}개')
    while pending:
        time.sleep(POLL); poll_once()

    # 3) 받기
    z = cl.req('GET', f'/characters/{cid}/zip', raw=True)
    zp = os.path.join(od, f'{name}_pixellab.zip'); open(zp, 'wb').write(z)
    ex = os.path.join(od, 'files'); shutil.rmtree(ex, ignore_errors=True); zipfile.ZipFile(io.BytesIO(z)).extractall(ex)
    fails = [(a['name'], j) for a in st['anims'].values() for j, s in a.get('done', {}).items() if s != 'completed']
    log(f'끝: {zp} 저장, 압축 풀어 {ex}' + (f' / 실패 {len(fails)}개 {fails}' if fails else ' / 실패 없음'))
    st['finished'] = time.strftime('%Y-%m-%d %H:%M'); save()
    return cost


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]; dry = '--dry' in sys.argv
    names = list(SETS) if args == ['all'] else (args or [next(iter(SETS))])
    for n in names:
        if n not in SETS: sys.exit(f'모르는 세트 {n}. 가능: {list(SETS)}')
    cl = Client('' if dry else token(), print)
    if not dry:
        b = cl.req('GET', '/balance'); print('잔량:', json.dumps(b, ensure_ascii=False)[:300])
    total = 0
    for n in names:
        try: total += run_set(cl, n, SETS[n], dry)
        except Exception as e: print(f'[{n}] 멈춤: {e}  (다시 실행하면 이어서 함)')
    print(f'예상 사용량 합계 약 {total}회' if dry else '모두 끝')


if __name__ == '__main__':
    main()

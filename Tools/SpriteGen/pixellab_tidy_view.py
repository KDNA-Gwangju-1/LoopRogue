"""다듬기 전후 비교 페이지: 동작마다 원본 / 강도별 결과를 나란히 움직여 보여 줌.
  python pixellab_tidy_view.py HeroHQ 0.1 0.3  -> 바탕화면\\픽셀랩 용사\\다듬기\\HeroHQ\\_전후비교.html"""
import base64, glob, json, os, re, sys
import pixellab_hero as H
from pixellab_tidy import OUT

def main():
    name = sys.argv[1] if len(sys.argv) > 1 else 'HeroHQ'; strengths = sys.argv[2:] or ['0.1', '0.3']
    cols = [('원본', os.path.join(H.SPR, name))] + [(f'다듬기 {s}', os.path.join(OUT, name, f's{s}')) for s in strengths]
    groups = {}
    for p in sorted(glob.glob(os.path.join(H.SPR, name, '*.png'))):
        m = re.match(r'(.+)_(\d+)\.png$', os.path.basename(p))
        if m: groups.setdefault(m.group(1), []).append((int(m.group(2)), os.path.basename(p)))
    order = lambda k: (['idle', 'walk', 'attack', 'dash', 'spin'].index(k.split('_')[0]) if k.split('_')[0] in ['idle', 'walk', 'attack', 'dash', 'spin'] else 9, k)
    data = {}
    for g in sorted(groups, key=order):
        fs = [f for _, f in sorted(groups[g])]
        data[g] = [[('data:image/png;base64,' + base64.b64encode(open(os.path.join(d, f), 'rb').read()).decode()) if os.path.exists(os.path.join(d, f)) else '' for f in fs] for _, d in cols]
    html = '''<!doctype html><meta charset="utf-8"><title>다듬기 전후 %s</title>
<style>body{background:#2b2b38;color:#eee;font-family:Malgun Gothic,sans-serif;margin:16px}
.row{display:flex;align-items:center;gap:18px;margin:6px 0}.lab{width:120px;font-weight:bold}
canvas{image-rendering:pixelated;background:#3a3a4c;border-radius:6px}.hd{display:flex;gap:18px;margin-left:138px}
.hd div{width:320px;text-align:center;font-weight:bold}</style>
<h2>%s 다듬기 전후 (움직임)</h2>
<div>속도 <input id=sp type=range min=2 max=20 value=8> <span id=spv>8</span> fps &nbsp; 배경 <input id=bgc type=color value="#3a3a4c"> &nbsp; <label><input id=step type=checkbox> 멈추고 한 장씩(클릭)</label></div>
<div class=hd>%s</div><div id=rows></div>
<script>const D=%s,S=5;let fps=8,t=0,manual=false;const all=[];
for(const [g,cols] of Object.entries(D)){const r=document.createElement('div');r.className='row';r.innerHTML='<div class=lab>'+g+'</div>';
 const imgs=cols.map(fr=>fr.map(u=>{const i=new Image();if(u)i.src=u;return i}));
 const cs=cols.map(()=>{const c=document.createElement('canvas');c.width=64*S;c.height=64*S;r.appendChild(c);return c});
 all.push({imgs,cs});document.getElementById('rows').appendChild(r)}
function draw(){for(const {imgs,cs} of all){imgs.forEach((fr,j)=>{const x=cs[j].getContext('2d');x.imageSmoothingEnabled=false;x.clearRect(0,0,320,320);const i=fr[t%%fr.length];if(i&&i.complete&&i.naturalWidth)x.drawImage(i,0,0,320,320)})}}
let last=0;function loop(ts){if(!manual&&ts-last>1000/fps){t++;last=ts;draw()}requestAnimationFrame(loop)}requestAnimationFrame(loop);
sp.oninput=()=>{fps=+sp.value;spv.textContent=fps};bgc.oninput=()=>document.querySelectorAll('canvas').forEach(c=>c.style.background=bgc.value);
step.onchange=()=>manual=step.checked;document.body.onclick=e=>{if(manual&&e.target.tagName=='CANVAS'){t++;draw()}};
</script>''' % (name, name, ''.join(f'<div>{t}</div>' for t, _ in cols), json.dumps(data))
    p = os.path.join(OUT, name, '_전후비교.html'); open(p, 'w', encoding='utf8').write(html); print(p, len(data), '동작')

if __name__ == '__main__':
    main()

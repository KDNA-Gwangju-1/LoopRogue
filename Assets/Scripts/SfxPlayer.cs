using UnityEngine;

namespace LoopRogue
{
    public enum Sfx
    {
        Hit,
        Crit,
        Kill,
        BossDown,
        Hurt,
        Slam,
        Warning,
        Dash,
        Spin,
        Block,
        Web,
        Fuse,
        Explosion,
        Appear,  // NPC 등장
        Curse,   // 저주 거래 성립
        ChestRattle, // 뽑기 상자 덜컹
        ChestOpen,   // 뽑기 상자 열림 - 올라가는 반짝임
        Fanfare,     // 뽑기 전설 이상
        GradeUp,     // 뽑기 상자 등급 한 칸 오름 - 음높이를 올려 가며 재생(PlayPitched)
    }

    /// <summary>효과음 - 음원 파일 없이 사인파/사각파/노이즈를 코드로 합성해 AudioClip을 만든다(처음 쓸 때 한 번).
    /// 씬마다 자기 오브젝트를 새로 만들고, Main 씬 카메라엔 AudioListener가 없어서 없으면 붙인다.
    /// 같은 소리가 연달아 나도 덜 단조롭게 재생할 때마다 피치를 조금씩 흔든다.</summary>
    public class SfxPlayer : MonoBehaviour
    {
        private const int SampleRate = 44100;
        private const int VoiceCount = 6;
        public const float MasterVolume = 0.45f;

        private static SfxPlayer _instance;
        private static AudioClip[] _clips;

        private AudioSource[] _voices;
        private int _nextVoice;

        public static void Play(Sfx sfx)
        {
            if (DamagePopup.Suppressed)
                return;

            if (_instance == null)
                _instance = Create();

            var clip = PickVariant(sfx.ToString()) ?? GetClip(sfx);
            var voice = _instance._voices[_instance._nextVoice];
            _instance._nextVoice = (_instance._nextVoice + 1) % VoiceCount;
            voice.pitch = Random.Range(0.92f, 1.08f);
            voice.PlayOneShot(clip, MasterVolume * GameSettings.SfxVolume); // × 설정 "효과음"(전체 볼륨은 AudioListener)
        }

        private static readonly System.Collections.Generic.Dictionary<string, AudioClip> FileClips = new System.Collections.Generic.Dictionary<string, AudioClip>();

        /// <summary>Resources 안 효과음 파일을 재생(10-23 - 보스 예고 효과음 칸). 파일이 없으면 false(호출부가 합성음으로).</summary>
        public static bool PlayFile(string resourcePath)
        {
            if (DamagePopup.Suppressed)
                return true; // 봇 중엔 소리 없이 - 합성음으로 넘기지도 않는다
            if (!FileClips.TryGetValue(resourcePath, out var clip))
                FileClips[resourcePath] = clip = Resources.Load<AudioClip>(resourcePath); // 없으면 null을 기억해 매번 찾지 않는다
            if (clip == null)
                return false;
            if (_instance == null)
                _instance = Create();
            var voice = _instance._voices[_instance._nextVoice];
            _instance._nextVoice = (_instance._nextVoice + 1) % VoiceCount;
            voice.pitch = 1f;
            voice.PlayOneShot(clip, MasterVolume * GameSettings.SfxVolume);
            return true;
        }

        /// <summary>음높이를 정해서 재생(무작위 흔들림 없음) - 뽑기 등급 오름처럼 점점 높아지는 소리.</summary>
        public static void PlayPitched(Sfx sfx, float pitch)
        {
            if (DamagePopup.Suppressed)
                return;
            if (_instance == null)
                _instance = Create();
            var voice = _instance._voices[_instance._nextVoice];
            _instance._nextVoice = (_instance._nextVoice + 1) % VoiceCount;
            voice.pitch = pitch;
            voice.PlayOneShot(PickVariant(sfx.ToString()) ?? GetClip(sfx), MasterVolume * GameSettings.SfxVolume);
        }

        private const string VariantRoot = "Sounds/Sfx/";
        private static readonly System.Collections.Generic.Dictionary<string, AudioClip[]> Variants = new System.Collections.Generic.Dictionary<string, AudioClip[]>();
        private static readonly System.Collections.Generic.Dictionary<string, int> LastVariant = new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>Resources/Sounds/Sfx/&lt;Sfx 이름&gt;/ 폴더에 음원 파일이 있으면 그중 하나를 고른다(12-14 - VARCO 효과음).
        /// 자주 나는 소리가 같은 파일만 반복되면 귀가 피곤해서, 3~4개를 넣어 두고 직전과 다른 것을 무작위로 돌려 쓴다.
        /// 폴더가 비었으면 null - 호출부가 코드 합성음을 쓴다.</summary>
        private static AudioClip PickVariant(string folder)
        {
            if (!Variants.TryGetValue(folder, out var list) || (list.Length > 0 && list[0] == null)) // 씬 정리 때 언로드됐으면 다시 읽는다
            {
                list = Variants[folder] = Resources.LoadAll<AudioClip>(VariantRoot + folder);
                LastVariant[folder] = -1;
            }
            if (list.Length == 0)
                return null;
            var pick = Random.Range(0, list.Length);
            if (list.Length > 1 && pick == LastVariant[folder])
                pick = (pick + Random.Range(1, list.Length)) % list.Length;
            LastVariant[folder] = pick;
            return list[pick];
        }

        /// <summary>용사가 몹을 맞혔을 때 - 몹 재질에 맞는 타격음(12-14). Sounds/Sfx/Hit_&lt;재질&gt;/ 에 파일이 있으면 그걸,
        /// 없으면 기존 Hit/Crit. 치명타는 재질 소리 위에 Crit 소리를 겹쳐서 구분한다.</summary>
        public static void PlayEnemyHit(string setName, bool critical)
        {
            if (DamagePopup.Suppressed)
                return;
            var material = HitMaterial(setName);
            var clip = material == null ? null : PickVariant("Hit_" + material);
            if (clip == null)
            {
                Play(critical ? Sfx.Crit : Sfx.Hit);
                return;
            }
            if (_instance == null)
                _instance = Create();
            var voice = _instance._voices[_instance._nextVoice];
            _instance._nextVoice = (_instance._nextVoice + 1) % VoiceCount;
            voice.pitch = Random.Range(0.92f, 1.08f) * (critical ? 0.9f : 1f); // 치명타는 살짝 낮고 묵직하게
            voice.PlayOneShot(clip, MasterVolume * GameSettings.SfxVolume);
            if (critical)
                Play(Sfx.Crit);
        }

        /// <summary>몹 그림 세트 이름 → 타격음 재질. 엘리트는 일반과 같은 재질. 모르는 몹(보스 등)은 null = 기본 타격음.</summary>
        public static string HitMaterial(string setName)
        {
            if (string.IsNullOrEmpty(setName))
                return null;
            if (setName.StartsWith("Elite"))
                setName = setName.Substring(5);
            return setName switch
            {
                "Jelly" or "Slime" or "Boss4Blob" => "Slime",               // 슬라임·분열 젤리
                "SkeletonArcher" or "ShieldSoldier" => "Bone",              // 해골 궁수·해골 방패병
                "Sentinel" or "MemoryKnight" => "Metal",                    // 반격병(강철 갑옷)·기억하는 기사
                "Mimic" => "Wood",
                // 도적·오크·고블린·주문술사·거미·보스 등은 null → 기본 Hit(Sounds/Sfx/Hit/ = 칼 휘두르는 소리, 12-14 사용자 결정)
                _ => null,
            };
        }

        private static SfxPlayer Create()
        {
            if (FindAnyObjectByType<AudioListener>() == null)
            {
                var cam = Camera.main;
                if (cam != null)
                    cam.gameObject.AddComponent<AudioListener>();
            }

            var go = new GameObject("SfxPlayer");
            var player = go.AddComponent<SfxPlayer>();
            player._voices = new AudioSource[VoiceCount];
            for (var i = 0; i < VoiceCount; i++)
            {
                var source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                player._voices[i] = source;
            }
            return player;
        }

        private static AudioClip GetClip(Sfx sfx)
        {
            _clips ??= new AudioClip[System.Enum.GetValues(typeof(Sfx)).Length];
            var index = (int)sfx;
            if (_clips[index] == null) // 런타임에 만든 클립은 씬 정리 때 언로드될 수 있어서 매번 확인
                _clips[index] = Synthesize(sfx);
            return _clips[index];
        }

        private static AudioClip Synthesize(Sfx sfx)
        {
            // 주파수가 변하는 소리라 위상을 누적하는 발진기를 쓴다(sin(f(t)·t)로 하면 내려가는 음이 중간에 뒤집힌다).
            var a = new Osc();
            var b = new Osc();
            return sfx switch
            {
                // 짧은 "퍽" - 낮은 사인 + 노이즈, 빨리 꺼짐
                Sfx.Hit => Build("sfx_hit", 0.07f, p => (a.Sine(170f * (1f - p * 0.4f)) * 0.7f + Noise() * 0.5f) * Decay(p, 6f)),
                // 치명타 - 더 높고 길게, 금속성 배음
                Sfx.Crit => Build("sfx_crit", 0.14f, p => (a.Sine(320f * (1f - p * 0.5f)) * 0.6f + b.Square(640f) * 0.15f + Noise() * 0.45f) * Decay(p, 4.5f)),
                // 처치 - 위에서 아래로 떨어지는 사각파
                Sfx.Kill => Build("sfx_kill", 0.16f, p => (a.Square(Mathf.Lerp(620f, 140f, p)) * 0.35f + Noise() * 0.25f * (1f - p)) * Decay(p, 3f)),
                // 보스 처치 - 길게 무너지는 저음 + 노이즈
                Sfx.BossDown => Build("sfx_bossdown", 0.6f, p => (a.Sine(Mathf.Lerp(140f, 40f, p)) * 0.8f + b.Square(Mathf.Lerp(300f, 60f, p)) * 0.2f + Noise() * 0.5f * (1f - p)) * Decay(p, 2.5f)),
                // 플레이어 피격 - 둔탁한 저음
                Sfx.Hurt => Build("sfx_hurt", 0.13f, p => (a.Sine(Mathf.Lerp(130f, 70f, p)) * 0.8f + Noise() * 0.35f) * Decay(p, 4f)),
                // 보스 예고 공격 발동 - 묵직한 쿵
                Sfx.Slam => Build("sfx_slam", 0.3f, p => (a.Sine(Mathf.Lerp(90f, 45f, p)) * 0.9f + Noise() * 0.6f * Decay(p, 10f)) * Decay(p, 3f)),
                // 예고 경고음 - 삑삑 두 번
                Sfx.Warning => Build("sfx_warning", 0.2f, p => a.Square(880f) * 0.18f * (p < 0.4f || (p > 0.55f && p < 0.95f) ? 1f : 0f)),
                // 대시 - 바람 가르는 "쉭"(노이즈가 점점 커졌다 빠짐)
                Sfx.Dash => Build("sfx_dash", 0.14f, p => Noise() * 0.5f * Mathf.Sin(p * Mathf.PI) + a.Sine(Mathf.Lerp(300f, 700f, p)) * 0.12f * (1f - p)),
                // 회전 베기 - 올라갔다 내려오는 휘두름
                Sfx.Spin => Build("sfx_spin", 0.2f, p => (Noise() * 0.4f + a.Sine(500f + 300f * Mathf.Sin(p * Mathf.PI)) * 0.25f) * Mathf.Sin(p * Mathf.PI)),
                // 방패에 막힘 - 금속성 "깡"(높은 배음 두 개가 오래 울림)
                Sfx.Block => Build("sfx_block", 0.18f, p => (a.Sine(1250f) * 0.35f + b.Sine(1870f) * 0.25f + Noise() * 0.3f * Decay(p, 25f)) * Decay(p, 7f)),
                // 거미줄 - 낮게 떨리는 "뿌직"
                Sfx.Web => Build("sfx_web", 0.18f, p => (a.Square(Mathf.Lerp(220f, 120f, p)) * 0.2f * (Mathf.Sin(p * 60f) > 0f ? 1f : 0.3f) + Noise() * 0.25f) * Decay(p, 4f)),
                // 도화선 - 점점 커지는 "치이익"
                Sfx.Fuse => Build("sfx_fuse", 0.3f, p => Noise() * 0.35f * p * (0.7f + 0.3f * Mathf.Sin(p * 90f))),
                // 폭발 - 길게 울리는 저음 쾅 + 노이즈
                Sfx.Explosion => Build("sfx_explosion", 0.55f, p => (a.Sine(Mathf.Lerp(80f, 30f, p)) * 0.9f + Noise() * 0.8f * Decay(p, 5f)) * Decay(p, 3f)),
                // NPC 등장 - 연기 "푸슉" + 위로 올라가는 반짝임
                Sfx.Appear => Build("sfx_appear", 0.45f, p => Noise() * 0.3f * Decay(p, 8f)
                    + a.Sine(Mathf.Lerp(520f, 1240f, p)) * 0.18f * Mathf.Sin(p * Mathf.PI) * (Mathf.Sin(p * 70f) > 0f ? 1f : 0.5f)),
                // 저주 거래 - 낮게 떨리며 깔리는 불협화음
                Sfx.Curse => Build("sfx_curse", 0.7f, p => (a.Sine(Mathf.Lerp(110f, 70f, p)) * 0.5f + b.Square(Mathf.Lerp(116f, 74f, p)) * 0.15f
                    + Noise() * 0.15f * Mathf.Sin(p * Mathf.PI)) * Decay(p, 1.8f)),
                // 뽑기 상자 덜컹 - 나무 "똑"
                Sfx.ChestRattle => Build("sfx_chest_rattle", 0.12f, p => (a.Sine(Mathf.Lerp(240f, 150f, p)) * 0.6f + Noise() * 0.45f * Decay(p, 25f)) * Decay(p, 9f)),
                // 뽑기 상자 열림 - 네 음 올라가는 반짝임
                Sfx.ChestOpen => Build("sfx_chest_open", 0.5f, p =>
                {
                    var step = Mathf.Min(3, (int)(p * 4f));
                    var f = new[] { 784f, 988f, 1175f, 1568f }[step];
                    var local = p * 4f - step;
                    return (a.Sine(f) * 0.28f + b.Sine(f * 2f) * 0.08f) * Decay(local, 4f) * (1f - p * 0.4f);
                }),
                // 전설 이상 - 도미솔도 팡파르 후 화음 울림
                Sfx.Fanfare => Build("sfx_fanfare", 1.1f, p =>
                {
                    var notes = new[] { 523f, 659f, 784f, 1047f };
                    if (p < 0.4f)
                    {
                        var step = Mathf.Min(3, (int)(p / 0.1f));
                        return a.Square(notes[step]) * 0.12f * Decay(p / 0.1f - step, 2f);
                    }
                    var q = (p - 0.4f) / 0.6f;
                    return (a.Square(523f) * 0.07f + b.Square(659f) * 0.06f + Mathf.Sin(2f * Mathf.PI * 784f * p * 1.1f) * 0.1f) * Decay(q, 2.5f);
                }),
                // 등급 오름 - 맑은 "띵"(배음 하나)
                Sfx.GradeUp => Build("sfx_grade_up", 0.28f, p => (a.Sine(880f) * 0.3f + b.Sine(1760f) * 0.12f) * Decay(p, 6f)),
                _ => Build("sfx_none", 0.01f, p => 0f),
            };
        }

        /// <summary>wave(진행률 0~1) → 샘플, 샘플 순서대로 한 번씩 부른다. 시작/끝 2ms는 클릭 소리 방지로 살짝 페이드.</summary>
        private static AudioClip Build(string name, float seconds, System.Func<float, float> wave)
        {
            var count = Mathf.Max(1, Mathf.RoundToInt(seconds * SampleRate));
            var data = new float[count];
            var fade = Mathf.Min(count / 2, SampleRate / 500);
            for (var i = 0; i < count; i++)
            {
                var p = (float)i / count;
                var edge = Mathf.Min(1f, Mathf.Min(i, count - 1 - i) / (float)Mathf.Max(1, fade));
                data[i] = Mathf.Clamp(wave(p) * edge, -1f, 1f);
            }

            var clip = AudioClip.Create(name, count, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>샘플마다 한 번 불러 위상을 한 칸 전진시키는 발진기.</summary>
        private class Osc
        {
            private float _phase;

            private float Advance(float freq)
            {
                _phase += freq / SampleRate;
                _phase -= Mathf.Floor(_phase);
                return _phase;
            }

            public float Sine(float freq) => Mathf.Sin(2f * Mathf.PI * Advance(freq));
            public float Square(float freq) => Advance(freq) < 0.5f ? 1f : -1f;
        }

        private static float Noise() => Random.Range(-1f, 1f);
        private static float Decay(float p, float rate) => Mathf.Exp(-rate * p);
    }
}

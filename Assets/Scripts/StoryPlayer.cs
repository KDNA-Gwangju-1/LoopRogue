using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace LoopRogue
{
    /// <summary>12-09 스토리 장면 재생 - 대사를 한 줄씩 NpcDialogUI에 띄운다(선택지 하나 "계속"/"닫기", Enter·Space·1·클릭으로 넘김, Esc = 장면 건너뛰기).
    /// 기억 장면(회상) 줄에서는 화면 전체에 주황빛 회상 막을 깐다. 장면마다 슬롯 저장에 "봤다"를 남겨 한 번만 나온다(시작할 때 바로 기록 - 건너뛰어도 다시 안 나온다).
    /// 봇·체험판·보스 러시·무한 모드·테스트 맵에서는 나오지 않는다. 방(RoomController)을 넘기면 재생 동안 입력을 잠그고 끝나면 원래대로 돌린다.</summary>
    public static class StoryPlayer
    {
        public enum Kind
        {
            Narration,  // 던전 장면 내레이션(3인칭)
            Memory,     // 기억 장면 내레이션(1인칭 회상)
            Talk,       // 지금의 대사
            MemoryTalk, // 기억 장면 속 대사
        }

        public readonly struct Line
        {
            public readonly Kind Kind;
            public readonly string Speaker; // 한국어(번역 열쇠) - 내레이션은 null
            public readonly string Text;    // 한국어(번역 열쇠)

            public Line(Kind kind, string speaker, string text)
            {
                Kind = kind;
                Speaker = speaker;
                Text = text;
            }

            public bool IsMemory => Kind == Kind.Memory || Kind == Kind.MemoryTalk;
        }

        private const string SeenKeyPrefix = "LoopRogue_Story_";

        public static bool Seen(string id) => Prefs.GetInt(SeenKeyPrefix + id, 0) == 1;

        /// <summary>모든 장면의 "봤다" 기록을 지운다(지금 슬롯) - 에디터 메뉴용.</summary>
        public static void ForgetAllSeen()
        {
            foreach (var (id, _) in StoryScenes.All)
                Prefs.DeleteKey(SeenKeyPrefix + id);
            Prefs.Save();
        }

        /// <summary>"봤다" 기록·조건과 상관없이 장면 하나를 바로 튼다(에디터 미리보기). 대화창이 없는 씬이면 만들어서 띄운다.</summary>
        public static bool Preview(string id, Action done = null)
        {
            var lines = StoryScenes.Get(id);
            if (lines == null || lines.Length == 0)
                return false;
            if (NpcDialogUI.Instance == null)
                NpcDialogUI.Create(); // 타이틀처럼 대화창이 없는 씬에서도 미리보기는 되게
            StoryRunner.Current?.Finish(); // 보던 장면이 있으면 먼저 끝낸다
            if (NpcDialogUI.IsOpen)
                NpcDialogUI.Instance.Close();
            PlayLines(lines, null, done, id);
            return true;
        }

        /// <summary>지금 장면을 틀 수 있는 상황인지(대화창이 있고, 봇·체험판·특수 모드가 아님).</summary>
        public static bool CanPlay =>
            NpcDialogUI.Instance != null && !NpcDialogUI.IsOpen && !Demo.On && !GameHUD.AutoPlayActive && !DamagePopup.Suppressed
            && !BossRush.Active && !BossRush.Trailer && !Endless.Active && !TestMap.Active;

        /// <summary>장면 id를 아직 안 봤으면 튼다. 틀었으면 true(끝나거나 건너뛰면 done), 안 틀었으면 false - 이때 done은 부르지 않으니 부르는 쪽이 이어 간다.</summary>
        public static bool Play(string id, RoomController room, Action done)
        {
            if (string.IsNullOrEmpty(id) || Seen(id) || !CanPlay)
                return false;
            var lines = StoryScenes.Get(id);
            if (lines == null || lines.Length == 0)
                return false;
            Prefs.SetInt(SeenKeyPrefix + id, 1);
            Prefs.Save();
            PlayLines(lines, room, done, id);
            return true;
        }

        /// <summary>장면 id를 아직 안 봤고 틀 수 있으면 "봤다"로 기록하고 대사를 돌려준다(아니면 null) - 장면 둘을 이어 붙여 PlayLines로 틀 때.</summary>
        public static Line[] Take(string id)
        {
            if (string.IsNullOrEmpty(id) || Seen(id) || !CanPlay)
                return null;
            var lines = StoryScenes.Get(id);
            if (lines == null || lines.Length == 0)
                return null;
            Prefs.SetInt(SeenKeyPrefix + id, 1);
            Prefs.Save();
            return lines;
        }

        /// <summary>"봤다" 기록 없이 대사 묶음을 바로 튼다(장면 둘을 이어 붙일 때 등).</summary>
        public static void PlayLines(IList<Line> lines, RoomController room, Action done, string sceneId = null)
        {
            var go = new GameObject("StoryRunner");
            go.AddComponent<StoryRunner>().Begin(lines, room, done, sceneId);
        }
    }

    /// <summary>StoryPlayer가 한 장면 동안 만드는 진행자 - 끝나면 스스로 사라진다.
    /// 배경 그림(StoryScenes.ArtFor): 장면에 그림이 있으면 화면 전체에 깔고(비율 유지, 화면을 꽉 채우게) 그 위에 회상 막, 맨 위에 대화창.
    /// 줄마다 그림이 바뀌면 짧게 페이드로 바꾼다.</summary>
    public class StoryRunner : MonoBehaviour
    {
        private static readonly Color MemoryVeil = new Color(0.42f, 0.24f, 0.06f, 0.38f);
        private const string MemoryBodyColor = "#F2D7A6";
        private const string NarrationBodyColor = "#C9CCD6";

        /// <summary>지금 재생 중인 장면(없으면 null).</summary>
        public static StoryRunner Current { get; private set; }

        private static int _finishedFrame = -1;

        /// <summary>장면이 도는 중이거나 방금(이 프레임) 끝났다 - 대사를 넘긴 1·클릭이 뒤에 깔린 레벨업 카드·유물 창까지 고르지 않게(12-16).
        /// 층 보스·기억하는 기사를 잡은 경험치로 레벨업 카드가 뜬 채 장면이 시작되면 그랬다.</summary>
        public static bool BlocksInput => Current != null || Time.frameCount == _finishedFrame;

        private IList<StoryPlayer.Line> _lines;
        private RoomController _room;
        private bool _roomWasLocked;
        private Action _done;
        private int _index;
        private bool _finished;
        private GameObject _veilCanvas;
        private Image _veil;
        private string _sceneId;
        private Texture2D[] _art;      // 줄마다 깔 그림(없으면 null)
        private RawImage _background;
        private AspectRatioFitter _backgroundFit;
        private Texture2D _shownArt;
        private float _fade = 1f;      // 0→1 페이드 진행
        private const float FadeSeconds = 0.35f;

        public void Begin(IList<StoryPlayer.Line> lines, RoomController room, Action done, string sceneId = null)
        {
            Current = this;
            _sceneId = sceneId;
            _lines = lines;
            _room = room;
            _done = done;
            if (_room != null)
            {
                _roomWasLocked = _room.IsInputLocked;
                _room.IsInputLocked = true;
            }
            BuildVeil();
            _art = new Texture2D[lines.Count];
            for (var i = 0; i < lines.Count; i++)
                _art[i] = StoryScenes.ArtFor(sceneId, i);
            _index = 0;
            ShowCurrent();
        }

        private void BuildVeil()
        {
            _veilCanvas = new GameObject("StoryVeilCanvas", typeof(RectTransform));
            _veilCanvas.transform.SetParent(transform, false);
            var canvas = _veilCanvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 49; // 대화창(50) 바로 아래, HUD 위
            var scaler = _veilCanvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);

            // 배경 그림 - 화면 크기 틀 안에서 그림 비율을 지키며 꽉 채운다(넘치는 쪽은 화면 밖으로).
            var holder = new GameObject("BackgroundHolder", typeof(RectTransform));
            holder.transform.SetParent(_veilCanvas.transform, false);
            HudUi.Stretch((RectTransform)holder.transform, 0f);
            var bgGo = new GameObject("Background", typeof(RectTransform));
            bgGo.transform.SetParent(holder.transform, false);
            _background = bgGo.AddComponent<RawImage>();
            _background.raycastTarget = false;
            _background.enabled = false;
            _backgroundFit = bgGo.AddComponent<AspectRatioFitter>();
            _backgroundFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;

            _veil = HudUi.CreateImage(_veilCanvas.transform, "MemoryVeil", MemoryVeil);
            _veil.raycastTarget = false;
            HudUi.Stretch(_veil.rectTransform, 0f);
            _veil.enabled = false;
        }

        private void ShowCurrent()
        {
            var ui = NpcDialogUI.Instance;
            if (ui == null)
            {
                Finish();
                return;
            }
            var line = _lines[_index];
            _veil.enabled = line.IsMemory;
            SetArt(_art[_index]);

            string speaker;
            string body = Loc.T(line.Text);
            switch (line.Kind)
            {
                case StoryPlayer.Kind.Narration:
                    speaker = "· · ·";
                    body = $"<color={NarrationBodyColor}>{body}</color>";
                    break;
                case StoryPlayer.Kind.Memory:
                    speaker = Loc.T("기억");
                    body = $"<color={MemoryBodyColor}><i>{body}</i></color>";
                    break;
                case StoryPlayer.Kind.MemoryTalk:
                    speaker = Loc.T(line.Speaker);
                    body = $"<color={MemoryBodyColor}>{body}</color>";
                    break;
                default:
                    speaker = Loc.T(line.Speaker);
                    break;
            }

            var last = _index >= _lines.Count - 1;
            ui.Show(speaker, body, new[]
            {
                new NpcDialogUI.Choice(last ? Loc.T("닫기") : Loc.T("계속"), Next),
            });
        }

        private void Next()
        {
            if (_finished)
                return;
            _index++;
            if (_index >= _lines.Count)
            {
                Finish();
                return;
            }
            ShowCurrent();
        }

        private void SetArt(Texture2D art)
        {
            if (art == _shownArt)
                return;
            _shownArt = art;
            _background.enabled = art != null;
            if (art == null)
                return;
            _background.texture = art;
            _backgroundFit.aspectRatio = art.height > 0 ? (float)art.width / art.height : 16f / 9f;
            _fade = 0f;
            _background.color = new Color(1f, 1f, 1f, 0f);
        }

        private void Update()
        {
            if (_background != null && _background.enabled && _fade < 1f)
            {
                _fade = Mathf.Min(1f, _fade + Time.unscaledDeltaTime / FadeSeconds);
                _background.color = new Color(1f, 1f, 1f, _fade);
            }
            // Esc로 닫았거나(장면 건너뛰기) 다른 곳에서 창을 닫았으면 끝낸다.
            if (!_finished && !NpcDialogUI.IsOpen)
                Finish();
        }

        public void Finish()
        {
            if (_finished)
                return;
            _finished = true;
            if (Current == this)
                Current = null;
            _finishedFrame = Time.frameCount;
            if (NpcDialogUI.Instance != null && NpcDialogUI.IsOpen)
                NpcDialogUI.Instance.Close();
            if (_room != null)
                _room.IsInputLocked = _roomWasLocked;
            var done = _done;
            _done = null;
            Destroy(gameObject);
            done?.Invoke();
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LoopRogue
{
    /// <summary>타이틀 씬(빌드 0번)의 진입점 - 게임 이름 + "게임 시작"(로비로) / "종료" 버튼. 버튼 클릭은
    /// LobbyBootstrap과 같은 방식(UGUI Button/EventSystem 없이 Pointer.current + 사각형 히트테스트)이라
    /// EventSystem 런타임 AddComponent 함정과 무관하다. 키보드로도 Enter/Space = 시작, Esc = 메뉴(PauseMenu).</summary>
    public class TitleBootstrap : MonoBehaviour
    {
        private const string LobbySceneName = "Lobby";

        private static readonly Color ButtonColor = new Color(0.25f, 0.28f, 0.35f);
        private static readonly Color StartButtonColor = new Color(0.2f, 0.45f, 0.25f);
        private static readonly Color ResetButtonColor = new Color(0.4f, 0.2f, 0.2f);
        private static readonly Color ResetConfirmColor = new Color(0.75f, 0.15f, 0.15f);
        // 도트 돌판 버튼(Resources/UI/Title/<이름>.png, <이름>_Hover.png - 배경과 같은 4배 픽셀)은 그림에 색이 있어서 흰색으로 두고,
        // 초기화 확인 대기 중에만 붉게 물들인다. 그림이 없으면 위 단색으로.
        private static readonly Color ResetConfirmTint = new Color(1f, 0.45f, 0.45f);
        private const float ResetConfirmWindow = 3f; // 첫 클릭 후 이 시간 안에 한 번 더 눌러야 초기화

        private readonly List<(RectTransform rect, Action onClick)> _buttons = new List<(RectTransform, Action)>();
        // 마우스를 올리면 횃불빛 그림으로 바꾼다.
        private readonly List<(RectTransform rect, Image image, Sprite normal, Sprite hover)> _hoverButtons =
            new List<(RectTransform, Image, Sprite, Sprite)>();

        private Text _resetLabel;
        private Image _resetImage;
        private float _resetConfirmUntil = -1f;

        // 테스트 배포용 버튼(오른쪽 아래) - 누르면 잠깐 안내 글로 바뀌었다가 돌아온다.
        private Text _surveyLabel;
        private Text _recordLabel;
        private float _playtestLabelUntil = -1f;

        private void Awake()
        {
            MusicPlayer.Play(MusicPlayer.Dungeon); // 타이틀은 일반 방과 같은 곡
            StageProgress.EnsureLoaded();
            BuildUI();
            _slotPanel = SaveSlotPanel.Create();
            // Esc 메뉴의 "로비로 이동"도 "게임 시작"처럼 슬롯부터(예전엔 고르지 않고 마지막 슬롯으로 바로 들어갔다)
            gameObject.AddComponent<PauseMenu>().Setup(OnStartPressed, () => !SaveSlotPanel.BlocksInput, showQuit: true);
        }

        private SaveSlotPanel _slotPanel; // 11-02 세이브 슬롯 - "게임 시작"을 누르면 슬롯부터

        private void OnStartPressed() => _slotPanel.Open(StartGame);

        /// <summary>무한 모드 - 기록·마석이 남을 본편 슬롯부터 고르고 바로 시작(끝나면 그 슬롯의 로비로).</summary>
        private void OnEndlessPressed() => _slotPanel.Open(Endless.Begin);

        private void Update()
        {
            if (PauseMenu.BlocksInput || OptionsPanel.BlocksInput || Playtest.QuitPromptOpen || SaveSlotPanel.BlocksInput)
                return; // Esc 메뉴·설정 창이 열려 있으면 뒤의 타이틀 버튼은 안 눌리게.

            HandleMouseClick();
            UpdateHover();

            // 확인 대기 시간이 지나면 초기화 버튼을 원래 상태로 되돌린다.
            if (_resetConfirmUntil > 0f && Time.unscaledTime > _resetConfirmUntil)
                SetResetButtonState(confirming: false);
            if (_playtestLabelUntil > 0f && Time.unscaledTime > _playtestLabelUntil)
                ResetPlaytestLabels();


            if (GameInput.Down(Key.Enter) || GameInput.Down(Key.Space))
                OnStartPressed();
        }

        private void HandleMouseClick()
        {
            var mouse = Pointer.current;
            if (mouse == null || !GameInput.PointerDown)
                return;

            var screenPos = GameInput.PointerPosition;
            foreach (var (rect, onClick) in _buttons)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint(rect, screenPos, null))
                {
                    onClick();
                    return;
                }
            }
        }

        private void UpdateHover()
        {
            var mouse = Pointer.current;
            if (mouse == null)
                return;
            var screenPos = GameInput.PointerPosition;
            foreach (var (rect, image, normal, hover) in _hoverButtons)
            {
                var sprite = RectTransformUtility.RectangleContainsScreenPoint(rect, screenPos, null) ? hover : normal;
                if (image.sprite != sprite)
                    image.sprite = sprite;
            }
        }

        // 트레일러 촬영 모드는 시작을 누르면 튜토리얼부터(끝나면 로비로)
        private static void StartGame() => SceneManager.LoadScene(BossRush.Trailer && !BossRush.TrailerTutorialStarted ? "Main" : LobbySceneName);

        private static void StartTutorial()
        {
            TutorialStage.RequestFromTitle();
            SceneManager.LoadScene("Main");
        }

        /// <summary>실수 방지로 두 번 눌러야 초기화된다 - 첫 클릭은 버튼을 빨갛게 바꾸고 "한 번 더"를 안내만 한다.</summary>
        private void OnResetClicked()
        {
            if (_resetConfirmUntil < 0f)
            {
                SetResetButtonState(confirming: true);
                return;
            }

            SaveReset.ResetAll();
            SetResetButtonState(confirming: false);
            _resetLabel.text = Loc.T("초기화 완료!");
        }

        private void SetResetButtonState(bool confirming)
        {
            _resetConfirmUntil = confirming ? Time.unscaledTime + ResetConfirmWindow : -1f;
            if (_resetImage.sprite != null)
                _resetImage.color = confirming ? ResetConfirmTint : Color.white;
            else
                _resetImage.color = confirming ? ResetConfirmColor : ResetButtonColor;
            _resetLabel.text = confirming ? Loc.T("정말 초기화? 한 번 더 클릭") : Loc.T("데이터 초기화");
        }

        private const float PlaytestLabelSeconds = 2.5f;

        private void OnSurveyClicked()
        {
            ResetPlaytestLabels();
            // 기록을 자동으로 복사한 뒤 설문을 연다(10-27 사용자 - 첫 칸에 Ctrl+V만)
            _surveyLabel.text = Playtest.CopyAndOpenSurvey() ? Loc.T("기록 복사 + 설문 열기 완료") : Loc.T("설문 링크가 아직 없어요");
            _playtestLabelUntil = Time.unscaledTime + PlaytestLabelSeconds;
        }

        private void OnCopyRecordClicked()
        {
            ResetPlaytestLabels();
            var count = Playtest.CopyRecord(); // 한 줄 기록 + 이 빌드의 플레이 기록 전체
            _recordLabel.text = count > 0 ? Loc.F("기록 {0}개 복사! 설문에 붙여 넣기", count) : Loc.T("복사했어요! 설문에 붙여 넣기");
            _playtestLabelUntil = Time.unscaledTime + PlaytestLabelSeconds;
        }

        private void ResetPlaytestLabels()
        {
            _playtestLabelUntil = -1f;
            _surveyLabel.text = Loc.T("설문 참여");
            _recordLabel.text = Loc.T("내 기록 복사");
        }

        /// <summary>CreateButton은 가운데 줄에 세우니, 테스트용 버튼은 오른쪽 아래 구석으로 옮긴다.</summary>
        private static void PlaceBottomRight(RectTransform rect, float bottom)
        {
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-24f, bottom);
        }

        /// <summary>종료 - 테스트 빌드(설문 링크가 있음)면 한 번 설문을 권하는 창부터.</summary>
        private static void QuitGame()
        {
            if (!Playtest.TryAskSurveyBeforeQuit(QuitNow))
                QuitNow();
        }

        private static void QuitNow()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void BuildUI()
        {
            var canvasGo = new GameObject("TitleCanvas", typeof(RectTransform));
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand; // 16:9가 아닌 화면에서도 잘리지 않게

            BuildBackground(canvasGo.transform);

            BuildLogo(canvasGo.transform);
            if (Demo.On)
                AddShadow(CreateLabel(canvasGo.transform, "DemoLabel", Loc.F("체험판 · 1~{0}층", Demo.LastStage), 22, FontStyle.Bold, new Color(1f, 0.85f, 0.4f), 70f, 400f, 32f), 2f);

            // 크기는 4의 배수 - 도트 그림(80x14 / 80x12 / 60x10)을 정확히 4배로.
            CreateButton(canvasGo.transform, "StartButton", StartButtonColor, -50f, 320f, 56f,
                Loc.T("게임 시작  [Enter]"), 24, OnStartPressed, "Start", new Color(1f, 0.9f, 0.65f));
            // 12-16 사용자 "로그루프 무한모드를 타이틀 화면에서" - 슬롯을 고르면 로비를 거치지 않고 바로 무한 모드(체험판엔 무한 모드 없음)
            var y = -122f;
            if (!Demo.On)
            {
                CreateButton(canvasGo.transform, "EndlessButton", ButtonColor, y, 320f, 48f,
                    Loc.T("무한 모드"), 20, OnEndlessPressed, "Quit", new Color(1f, 0.82f, 0.55f));
                y -= 62f;
            }
            CreateButton(canvasGo.transform, "OptionsButton", ButtonColor, y, 320f, 48f,
                Loc.T("설정"), 20, () => OptionsPanel.Open(), "Quit");
            y -= 62f;
            CreateButton(canvasGo.transform, "QuitButton", ButtonColor, y, 320f, 48f,
                Loc.T("종료"), 20, QuitGame, "Quit");

            // 키보드 단축키는 일부러 안 둔다 - 실수로 눌려서 데이터가 날아가면 안 되니 마우스로만.
            var resetRect = CreateButton(canvasGo.transform, "ResetButton", ResetButtonColor, y - 78f, 240f, 40f,
                Loc.T("데이터 초기화"), 16, OnResetClicked, "Reset", new Color(1f, 0.82f, 0.78f));
            _resetImage = resetRect.GetComponent<Image>();
            _resetLabel = resetRect.GetComponentInChildren<Text>();

            // 테스트 배포용 - 설문 링크 열기 / 설문에 붙여 넣을 기록 복사(한 줄 기록 + 이 빌드의 플레이 기록 전체 - 예전 "플레이 기록 폴더" 버튼은 10-27에 뺌)
            var surveyRect = CreateButton(canvasGo.transform, "SurveyButton", ButtonColor, 0f, 240f, 40f,
                Loc.T("설문 참여"), 16, OnSurveyClicked, "Reset", new Color(0.85f, 0.93f, 1f));
            PlaceBottomRight(surveyRect, 76f);
            _surveyLabel = surveyRect.GetComponentInChildren<Text>();
            var recordRect = CreateButton(canvasGo.transform, "RecordButton", ButtonColor, 0f, 240f, 40f,
                Loc.T("내 기록 복사"), 16, OnCopyRecordClicked, "Reset", new Color(0.85f, 0.93f, 1f));
            PlaceBottomRight(recordRect, 24f);
            _recordLabel = recordRect.GetComponentInChildren<Text>();

            // 튜토리얼 스테이지 다시 하기(왼쪽 아래) - 죽을 일 없는 방 4개, 끝나면 타이틀로
            var tutorialRect = CreateButton(canvasGo.transform, "TutorialButton", ButtonColor, 0f, 240f, 40f,
                Loc.T("튜토리얼"), 16, StartTutorial, "Reset", new Color(1f, 0.93f, 0.75f));
            tutorialRect.anchorMin = tutorialRect.anchorMax = tutorialRect.pivot = new Vector2(0f, 0f);
            tutorialRect.anchoredPosition = new Vector2(24f, 24f);
        }

        /// <summary>도트 던전 그림(Resources/Backgrounds/TitleDungeon, 320x180) - 화면 비율이 16:9가 아니어도 빈틈 없이 덮게
        /// 비율 유지 + 넘치는 쪽은 잘림. 그림이 없으면 예전 단색. 위에 얇은 어둠을 깔아 제목·버튼이 묻히지 않게.</summary>
        private static void BuildBackground(Transform parent)
        {
            var sprite = PixelUi.Get("Backgrounds/TitleDungeon");

            var background = new GameObject("Background", typeof(RectTransform));
            background.transform.SetParent(parent, false);
            var image = background.AddComponent<Image>();
            var bgRect = background.GetComponent<RectTransform>();
            bgRect.anchorMin = new Vector2(0.5f, 0.5f);
            bgRect.anchorMax = new Vector2(0.5f, 0.5f);
            bgRect.sizeDelta = new Vector2(1280f, 720f);
            if (sprite != null)
            {
                image.sprite = sprite;
                var fitter = background.AddComponent<AspectRatioFitter>();
                fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fitter.aspectRatio = sprite.rect.width / sprite.rect.height;
            }
            else
            {
                image.color = new Color(0.08f, 0.09f, 0.12f);
                bgRect.anchorMin = Vector2.zero;
                bgRect.anchorMax = Vector2.one;
                bgRect.offsetMin = Vector2.zero;
                bgRect.offsetMax = Vector2.zero;
            }

            var shade = new GameObject("Shade", typeof(RectTransform));
            shade.transform.SetParent(parent, false);
            shade.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.3f);
            var shadeRect = shade.GetComponent<RectTransform>();
            shadeRect.anchorMin = Vector2.zero;
            shadeRect.anchorMax = Vector2.one;
            shadeRect.offsetMin = Vector2.zero;
            shadeRect.offsetMax = Vector2.zero;
        }

        /// <summary>도트 로고(Resources/UI/Title/Logo.png - LOOP는 불꽃색, ROGUE는 돌색, 첫 O는 도는 화살표)를 배경·버튼과 같은
        /// 4배 픽셀로. 그림이 없으면 예전 글자 제목.</summary>
        private static void BuildLogo(Transform parent)
        {
            const float pixelScale = 4f;
            var sprite = PixelUi.Get("UI/Title/Logo");
            if (sprite == null)
            {
                var title = CreateLabel(parent, "Title", "LoopRogue", 72, FontStyle.Bold, Color.white, 150f, 800f, 90f);
                AddShadow(title, 4f);
                return;
            }

            var go = new GameObject("Logo", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.AddComponent<Image>().sprite = sprite;
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = PixelUi.PxSize(sprite) * pixelScale;
            rect.anchoredPosition = new Vector2(0f, 150f);
        }

        private static void AddShadow(Text text, float distance)
        {
            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            shadow.effectDistance = new Vector2(distance, -distance);
        }

        private static Text CreateLabel(Transform parent, string goName, string content, int fontSize,
            FontStyle style, Color color, float y, float width, float height)
        {
            var go = new GameObject(goName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.alignment = TextAnchor.MiddleCenter;
            text.fontSize = fontSize;
            text.fontStyle = style;
            text.color = color;
            text.text = content;

            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(0f, y);
            return text;
        }

        private RectTransform CreateButton(Transform parent, string goName, Color bgColor, float y, float width, float height,
            string content, int fontSize, Action onClick, string spriteName = null, Color? textColor = null)
        {
            var go = new GameObject(goName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            var normal = spriteName != null ? PixelUi.Get($"UI/Title/{spriteName}") : null;
            var hover = spriteName != null ? PixelUi.Get($"UI/Title/{spriteName}_Hover") : null;
            if (normal != null)
                image.sprite = normal;
            else
                image.color = bgColor;

            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(0f, y);

            var label = CreateLabel(go.transform, goName + "Label", content, fontSize, FontStyle.Normal,
                normal != null && textColor.HasValue ? textColor.Value : Color.white, 0f, width - 20f, height);
            if (normal != null)
            {
                AddShadow(label, 2f);
                if (hover != null)
                    _hoverButtons.Add((rect, image, normal, hover));
            }

            _buttons.Add((rect, onClick));
            return rect;
        }
    }
}

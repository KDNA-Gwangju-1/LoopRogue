using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LoopRogue
{
    /// <summary>체력/레벨/방-루프 진행도 표시 + 레벨업 업그레이드 카드 + 승리/루프리셋 안내. 전부
    /// 코드로 UGUI를 생성한다(에디터로 씬에 직접 배치할 수 없는 환경이라 - StoryRPG의 CharacterStatUI
    /// 등과 동일한 이유).</summary>
    public class GameHUD : MonoBehaviour
    {
        private static readonly Color PanelColor = new Color(0.08f, 0.08f, 0.08f, 0.85f);

        private PlayerActor _player;

        private Text _levelText;
        private Text _goldText;
        private int _shownGold = -1;
        private Text _progressText;
        private Text _skillText;

        // 아래 가운데 액션바 - 체력/경험치 막대 + Q/E 스킬 칸(퀵슬롯 1/2/3 칸은 InventoryUI가 같은 줄에 그린다).
        private HudBar _hpBar;
        private HudBar _expBar;
        private HudSlot _dashSlot;
        private HudSlot _spinSlot;
        private int _dashCooldownMax = PlayerActor.DashCooldownTurns;
        private Sprite _dashIcon;
        private Sprite _dashReturnIcon; // 특성 "되돌아오기"
        private int _spinCooldownMax = PlayerActor.SpinCooldownTurns;
        private int _lastDashCooldown;
        private int _lastSpinCooldown;
        // 무한 모드 스킬 칸 Z·X
        private HudSlot[] _endlessSlots;
        private readonly int[] _endlessCooldownMax = new int[EndlessSkills.SlotCount];
        private readonly int[] _lastEndlessCooldown = new int[EndlessSkills.SlotCount];
        private readonly EndlessSkill?[] _endlessShown = new EndlessSkill?[EndlessSkills.SlotCount];

        // 상단 중앙 타겟 체력바 - 마지막으로 때린 적 하나만 보여준다. 그 적이 죽어서 Destroy되면
        // (Unity의 파괴된 오브젝트 == null) 자동으로 숨는다(방 전환으로 몹이 전부 지워질 때도 동일).
        private EnemyActor _target;
        private GameObject _targetPanel;
        private RectTransform _targetFill;
        private Image _targetFillImage;
        private Text _targetText;

        // 상태창(스탯 전체 보기) - Tab 키 또는 오른쪽 위 버튼으로 여닫는다. 버튼 클릭은 로비와 같은
        // 수동 사각형 히트테스트(EventSystem 없음). 열려 있어도 게임 진행은 막지 않는다(정보 표시만).
        // 글이 화면보다 길면(장비 효과 줄이 많을 때) 휠/스크롤바로 넘겨 본다.
        private RectTransform _canvasRect;
        private RectTransform _statButtonRect;
        private ScrollTextPanel _statPanel;
        // 가진 유물 - 상태창 왼쪽 별도 패널(상태창 안에 넣으면 장비 효과 줄이 많을 때 아래가 잘려서 안 보였다).
        private ScrollTextPanel _ownedRelicPanel;

        private GameObject _upgradePanel;
        private List<UpgradeOption> _pendingOptions;

        /// <summary>카드 창이 입력을 받기 시작하는 프레임(유물 창 _relicInputFromFrame과 같은 이유, 12-16) - 저주 상인 거래("레벨업 카드 1장")를
        /// 1/2/3·클릭으로 고른 바로 그 프레임에 카드가 뜨면 같은 키·클릭이 카드까지 골라 버렸다. 카드를 연달아 받을 때도 한 번에 두 장 넘어가지 않는다.</summary>
        private int _upgradeInputFromFrame;
        private GameObject _bannerGo;
        private Text _bannerText;
        private Coroutine _bannerRoutine;
        private GameObject _victoryPanel;
        private Text _victoryText;
        private Action _onStageClearContinue;
        private GameObject _deathPanel;
        private Text _deathPenaltyText;
        private Action<int> _onContinueAfterDeath;
        private Action _onReturnToLobby;

        // 시작 방 고르기("방을 자유롭게 들어갈 수 있게", 깬 뒤엔 다음 방으로) - 처음엔 11개 전부였다가 사용자 결정으로 이 층에서 깬 방 바로 다음까지만 열림(StageProgress.RoomsCleared) -
        // 스테이지 입장 창과 사망 창이 "방 지도 한 줄"(RoomMapView) 하나를 같이 쓴다.
        // 봇은 항상 방1부터(밸런스 측정 기준 유지) - 봇이 켜져 있으면 입장 창은 아예 안 뜨고, ChooseDeathContinue는 방1.
        public static bool AutoPlayActive;
        private GameObject _roomSelectPanel;
        private Text _roomSelectTitle;
        private RoomMapView _roomMap;
        private Action<int> _onRoomSelected;

        /// <summary>층 입장 시작 방 고르기 창이 떠 있는지(모바일 "확인" 버튼용).</summary>
        public bool IsRoomSelectOpen => _onRoomSelected != null;

        /// <summary>오른쪽 위 능력치 창이 열려 있는지(모바일 "메뉴" 버튼이 그 위를 가리지 않게).</summary>
        public bool IsStatPanelOpen => _statPanel != null && _statPanel.Root.activeSelf;
        private int _roomCount;

        // 기믹 게이지(10-25 사용자) - 보스 머리 위 남은 턴 글자는 멀리 가면 화면 밖이라, 같은 시계를 타겟 체력바 아래 막대로도 보여 준다.
        // 목록은 RoomController.HudTimers()가 매 프레임 준다(LoopManager가 Room을 꽂아 줌). 배너는 막대 수만큼 아래로 밀린다.
        public RoomController Room { get; set; }
        private readonly List<GimmickGauge> _gimmickBars = new List<GimmickGauge>();
        private RectTransform _bannerRect;
        private const float GaugeHeight = GimmickGauge.IconBox; // 둥근 아이콘 받침 높이(막대는 28)
        private const float GaugeGap = 2f;
        private static readonly Color GaugeColor = new Color(0.95f, 0.6f, 0.15f);
        private static readonly Color GaugeDangerColor = new Color(0.9f, 0.18f, 0.18f);
        private static readonly Color GaugeBuffColor = new Color(0.35f, 0.8f, 0.4f);

        public void Initialize(PlayerActor player)
        {
            _player = player;
            BuildUI();

            _player.Levels.OnExpChanged += Refresh;
            _player.Levels.OnLevelUp += _ => Refresh();
            _player.Levels.OnUpgradeChoicesReady += ShowUpgradeChoices;
            _player.OnAttackedEnemy += enemy => _target = enemy;
            Achievements.Unlocked += OnAchievementUnlocked;
            Codex.Discovered += OnCodexDiscovered;

            Refresh();
        }

        private void OnDestroy()
        {
            EndDeathSlowMo(); // 연출 도중 씬이 바뀌어도 느린 화면이 남지 않게
            Achievements.Unlocked -= OnAchievementUnlocked;
            Codex.Discovered -= OnCodexDiscovered;
        }

        private void OnCodexDiscovered(CodexEntry entry)
        {
            if (!AutoPlayActive)
                ShowMessage(Loc.F("<color=#B9A0FF>도감 기록</color> {0}", entry.Name));
        }

        private void OnAchievementUnlocked(AchievementDef def)
        {
            if (!AutoPlayActive)
                ShowMessage(Loc.F("<color=#FFD966>업적 달성!</color> {0} - 칭호 「{1}」", def.Name, def.Title));
        }

        // 체력은 전투 중 실시간으로 바뀌므로 매 프레임 새로고침한다 - LevelSystem 이벤트만으로는
        // HP 변화(공격당한 순간)를 못 잡는다(StoryRPG CharacterStatUI와 같은 이유의 폴링).
        private void Update()
        {
            ApplyCameraViewport();
            Refresh();
            HandleStatPanelToggle();
            HandleStatPanelScroll();
            HandleUpgradeSelection();
            HandleRelicChoice();
            // 12-16 대화창·스토리 장면이 떠 있거나 방금 닫힌 프레임엔 사망·방 고르기·클리어 창이 키를 안 읽는다 - 대사를 넘긴 Enter/Space가
            // 뒤 창까지 확정했다(마지막 대사를 Enter로 닫은 프레임에 클리어 창이 바로 넘어감, 기사를 잡아 장면이 뜬 턴에 남은 몹에게 죽으면 사망 창이 같이 넘어감).
            if (NpcDialogUI.BlocksInput || StoryRunner.BlocksInput)
                return;
            HandleDeathCause();
            HandleDeathChoice();
            HandleRoomSelect();
            HandleStageClearChoice();
        }

        /// <summary>스테이지 입장 시 시작 방 고르기 - 고르기 전까지는 호출부(LoopManager)가 입력을 잠가둔다.</summary>
        public void ShowRoomSelect(int stage, IReadOnlyList<RoomDefinition> rooms, int defaultRoom, Action<int> onSelected)
        {
            _mapChoiceOpenedFrame = Time.frameCount;
            _onRoomSelected = onSelected;
            _roomCount = rooms.Count;
            _roomSelectTitle.text = Loc.F("{0}층 - 어디서 시작할까?", stage);
            _roomMap ??= new RoomMapView(_roomSelectPanel.transform, rooms.Count);
            _roomMap.Show(_roomSelectPanel.transform, new Vector2(0f, 0f), rooms, defaultRoom);
            _roomSelectPanel.SetActive(true);
        }

        /// <summary>시작 방 고르기·사망 창이 열린 프레임 - 그 프레임엔 확정 입력을 안 받는다(대기 스페이스를 누른 턴에 죽으면
        /// 같은 스페이스가 곧바로 "계속하기"로 읽혀 창을 보기도 전에 넘어가지 않게).</summary>
        private int _mapChoiceOpenedFrame = -1;

        private void HandleRoomSelect()
        {
            if (_onRoomSelected == null || Time.frameCount <= _mapChoiceOpenedFrame || !_roomMap.HandleInput())
                return;

            var callback = _onRoomSelected;
            _onRoomSelected = null;
            _roomSelectPanel.SetActive(false);
            callback(_roomMap.Selected);
        }

        /// <summary>스테이지 보스를 잡은 직후 뜨는 안내 - Enter 한 번으로 로비로 이동한다(사망 때와
        /// 달리 "계속하기"가 없다 - 이 스테이지는 이미 클리어돼서 더 볼 일이 없다).</summary>
        private void HandleStageClearChoice()
        {
            if (_onStageClearContinue == null)
                return;

            // 보스 처치 경험치로 레벨업 카드가 같이 떴으면 카드부터 고르게 한다 - 그 사이엔 클리어
            // 창을 숨기고 Enter도 무시(안 그러면 카드를 못 고른 채 로비로 넘어가 레벨업 보상이 날아감).
            _victoryPanel.SetActive(_pendingOptions == null);
            if (_pendingOptions != null)
                return;

            if (!GameInput.Down(Key.Enter))
                return;

            ConfirmStageClear();
        }

        // ---- 보스 처치 유물 고르기 - 레벨업 카드가 같이 떴으면 카드부터(숫자키가 겹치므로 그 사이엔 창을 숨긴다) ----
        private GameObject _relicPanel;
        private List<RelicType> _pendingRelics;
        private Action<RelicType> _onRelicPicked;

        public IReadOnlyList<RelicType> PendingRelicOptions => _pendingOptions == null ? _pendingRelics : null;

        public void ShowRelicChoice(List<RelicType> options, Action<RelicType> onPicked)
        {
            _pendingRelics = options;
            _onRelicPicked = onPicked;
            _relicInputFromFrame = Time.frameCount + 1;

            foreach (Transform child in _relicPanel.transform)
                Destroy(child.gameObject);
            _relicCards.Clear();

            var title = CreateLabel(_relicPanel.transform, Endless.Active ? Loc.T("유물을 하나 고르세요 (이번 판 동안)") : Loc.T("보스 처치! 유물을 하나 고르세요 (영구 적용)"), new Vector2(10f, -45f), new Vector2(-10f, -10f));
            title.alignment = TextAnchor.MiddleCenter;
            title.fontSize = 18;
            title.fontStyle = FontStyle.Bold;

            for (var i = 0; i < options.Count; i++)
            {
                var relic = options[i];
                var cardGo = new GameObject("Relic_" + i, typeof(RectTransform));
                cardGo.transform.SetParent(_relicPanel.transform, false);
                var rect = cardGo.GetComponent<RectTransform>();
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(460f, 70f);
                rect.anchoredPosition = new Vector2(0f, 60f - i * 85f);
                var relicColor = Relics.IsBossRelic(relic) ? new Color(0.85f, 0.35f, 0.25f, 0.35f) : new Color(0.7f, 0.4f, 1f, 0.25f);
                var relicImage = cardGo.AddComponent<Image>();
                relicImage.color = PixelUi.Slice(relicImage, "Button") ? PixelUi.Tint(relicColor, 0.5f) : relicColor;
                _relicCards.Add((rect, relicImage, relicImage.color));

                var text = CreateLabel(cardGo.transform, string.Empty, Vector2.zero, Vector2.zero);
                text.rectTransform.anchorMin = Vector2.zero;
                text.rectTransform.anchorMax = Vector2.one;
                text.rectTransform.offsetMin = Vector2.zero;
                text.rectTransform.offsetMax = Vector2.zero;
                text.alignment = TextAnchor.MiddleCenter;
                text.fontSize = 15;
                text.text = $"[{i + 1}] {Relics.Name(relic)}{(Relics.IsBossRelic(relic) && !Endless.Active ? Loc.T("  (보스 전용 - 지금 아니면 못 얻음)") : "")}\n{Relics.Description(relic)}";

                // 왼쪽에 유물 그림(16x16 도트 3배) - 그림이 있으면 글자를 오른쪽으로 민다.
                var sprite = PixelUi.Get($"UI/Relics/Relic_{relic}");
                if (sprite != null)
                {
                    var icon = HudUi.CreateImage(cardGo.transform, "Icon", Color.white);
                    icon.sprite = sprite;
                    var iconRect = icon.rectTransform;
                    iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 0.5f);
                    iconRect.pivot = new Vector2(0f, 0.5f);
                    iconRect.sizeDelta = new Vector2(48f, 48f);
                    iconRect.anchoredPosition = new Vector2(12f, 0f);
                    text.rectTransform.offsetMin = new Vector2(64f, 0f);
                }
            }
        }

        /// <summary>유물 창이 입력을 받기 시작하는 프레임 - 창이 보이게 된 다음 프레임부터. 보스 경험치로 뜬 레벨업 카드를 1/2/3·클릭으로 고른
        /// 바로 그 프레임에 카드가 닫히면서 유물 창이 같은 키·클릭을 또 읽어, 창이 보이기도 전에 유물이 저절로 골라지던 버그.</summary>
        private int _relicInputFromFrame;

        private void HandleRelicChoice()
        {
            if (_pendingRelics == null)
                return;
            var visible = _pendingOptions == null;
            if (visible && !_relicPanel.activeSelf)
                _relicInputFromFrame = Time.frameCount + 1;
            _relicPanel.SetActive(visible);
            if (!visible || Time.frameCount < _relicInputFromFrame || StoryRunner.BlocksInput)
                return;

            var index = GameInput.Down(Key.Digit1) ? 0 : GameInput.Down(Key.Digit2) ? 1 : GameInput.Down(Key.Digit3) ? 2 : -1;
            if (index < 0)
                index = ClickedCard(_relicCards);
            ChooseRelic(index);
        }

        public void ChooseRelic(int index)
        {
            if (_pendingRelics == null || _pendingOptions != null || index < 0 || index >= _pendingRelics.Count)
                return;
            var picked = _pendingRelics[index];
            var callback = _onRelicPicked;
            _pendingRelics = null;
            _onRelicPicked = null;
            _relicPanel.SetActive(false);
            callback?.Invoke(picked);
        }

        // ---- 외부(자동 플레이 봇) 조작용 - 키 입력과 같은 동작을 그대로 호출한다 ----
        public IReadOnlyList<UpgradeOption> PendingUpgradeOptions => _pendingOptions;
        public bool IsDeathChoiceOpen => _onContinueAfterDeath != null && _pendingOptions == null;
        public bool IsStageClearOpen => _onStageClearContinue != null && _pendingOptions == null;

        public void ConfirmStageClear()
        {
            if (_onStageClearContinue == null || _pendingOptions != null)
                return;

            var callback = _onStageClearContinue;
            _onStageClearContinue = null;
            _victoryPanel.SetActive(false);
            callback();
        }

        /// <summary>봇용 - 항상 방1부터(사람은 Enter로 고른 방부터).</summary>
        public void ChooseDeathContinue() => ChooseDeathContinue(0);

        private void ChooseDeathContinue(int startRoom)
        {
            var callback = _onContinueAfterDeath;
            if (callback == null || _pendingOptions != null)
                return;
            ClearDeathChoice();
            callback(startRoom);
        }

        public void ChooseDeathLobby()
        {
            var callback = _onReturnToLobby;
            if (callback == null || _pendingOptions != null)
                return;
            ClearDeathChoice();
            callback();
        }

        /// <summary>사망 직후 뜨는 선택지("계속하기" vs "로비로 이동") - 마우스 없이 Enter/L 키로만
        /// 고른다(업그레이드 카드와 같은 컨벤션).</summary>
        private void HandleDeathChoice()
        {
            if (_onContinueAfterDeath == null)
                return;

            // 레벨업 카드가 같이 떠 있으면(몹을 잡아 레벨업한 그 턴에 죽음) 카드부터 고르게 한다 - 그 사이엔 사망 창을
            // 숨기고 입력도 무시(안 그러면 L로 로비에 가서 레벨만 오르고 카드 보상이 날아감). 클리어 창과 같은 방식.
            var visible = _pendingOptions == null;
            if (visible && !_deathPanel.activeSelf)
                _mapChoiceOpenedFrame = Time.frameCount;
            _deathPanel.SetActive(visible);
            if (!visible || Time.frameCount <= _mapChoiceOpenedFrame)
                return;

            ClickedCard(_deathButtons); // 마우스를 올린 버튼만 밝게(클릭은 RegisterTap이 키로 바꿔 준다)
            if (_roomMap.HandleInput())
                ChooseDeathContinue(_roomMap.Selected);
            else if (GameInput.Down(Key.Digit1)) // 11-02 사용자 L → 1(Esc 메뉴와 같게)
                ChooseDeathLobby();
        }

        private void ClearDeathChoice()
        {
            _onContinueAfterDeath = null;
            _onReturnToLobby = null;
            _deathPanel.SetActive(false);
        }

        /// <summary>업그레이드 카드는 숫자키 1/2/3 또는 카드 클릭(터치)으로 고른다 - EventSystem 없이(런타임에 붙이면 기본 액션
        /// 바인딩이 비어 클릭이 씹히는 함정) 다른 버튼처럼 GameInput + 사각형 히트테스트(ClickedCard)로 직접 읽는다.</summary>
        private void HandleUpgradeSelection()
        {
            if (_pendingOptions == null || StoryRunner.BlocksInput // 스토리 장면 중엔 카드를 고르지 않는다(장면이 끝나면 그대로 고르면 된다)
                || Time.frameCount < _upgradeInputFromFrame)
                return;

            var index = -1;
            if (GameInput.Down(Key.Digit1)) index = 0;
            else if (GameInput.Down(Key.Digit2)) index = 1;
            else if (GameInput.Down(Key.Digit3)) index = 2;
            if (index < 0)
                index = ClickedCard(_upgradeCards);

            ChooseUpgrade(index);
        }

        // ---- 카드 클릭 - 레벨업 카드·보스 유물 카드를 마우스(터치)로도 고른다. 마우스를 올린 카드는 밝게. ----
        private readonly List<(RectTransform Rect, Image Image, Color Color)> _upgradeCards = new List<(RectTransform, Image, Color)>();
        private readonly List<(RectTransform Rect, Image Image, Color Color)> _relicCards = new List<(RectTransform, Image, Color)>();

        /// <summary>이번 프레임 클릭한 카드 번호(없으면 -1). 마우스가 올라간 카드는 밝게 칠한다.</summary>
        private static int ClickedCard(List<(RectTransform Rect, Image Image, Color Color)> cards)
        {
            if (PauseMenu.BlocksInput || OptionsPanel.BlocksInput)
                return -1;
            var pos = GameInput.PointerPosition;
            var clicked = -1;
            for (var i = 0; i < cards.Count; i++)
            {
                var (rect, image, color) = cards[i];
                if (rect == null)
                    continue;
                var over = RectTransformUtility.RectangleContainsScreenPoint(rect, pos, null);
                image.color = over ? Color.Lerp(color, Color.white, 0.35f) : color;
                if (over && GameInput.PointerDown)
                    clicked = i;
            }
            return clicked;
        }

        public void ChooseUpgrade(int index)
        {
            if (_pendingOptions == null || index < 0 || index >= _pendingOptions.Count)
                return;

            var option = _pendingOptions[index];
            _pendingOptions = null;
            _upgradePanel.SetActive(false);
            _player.Levels.ChooseUpgrade(option); // 이어서 레벨업·보너스 카드가 있으면 여기서 다시 ShowUpgradeChoices
        }

        private void Refresh()
        {
            if (_player?.Stats == null)
                return;

            var stats = _player.Stats;
            var levels = _player.Levels;

            var maxHp = Mathf.Max(1f, stats.MaxHealth);
            var (shownHp, shownMaxHp) = ShownHealthPair(stats.CurrentHealth, stats.MaxHealth);
            _hpBar.Set(stats.CurrentHealth / maxHp, stats.Shield >= 1f
                ? Loc.F("{0:0} / {1:0}  <color=#9FD8FF>+보호막 {2:0}</color>", shownHp, shownMaxHp, stats.Shield)
                : $"{shownHp:0} / {shownMaxHp:0}");
            _hpBar.SetOverlay(stats.CurrentHealth / maxHp, stats.Shield / maxHp); // 체력 끝에 이어 흰 보호막
            var expRatio = levels.IsMaxLevel ? 1f : levels.Exp / (float)Mathf.Max(1, levels.ExpToNext);
            _expBar.Set(expRatio, levels.IsMaxLevel
                ? $"Lv.{levels.Level}   EXP MAX"
                : $"Lv.{levels.Level}   EXP {levels.Exp} / {levels.ExpToNext}  [{expRatio * 100f:0.00}%]");
            var title = Achievements.EquippedTitle;
            _levelText.text = title != null
                ? $"Lv.{levels.Level} <size=12><color=#FFD966>「{title.Title}」</color></size>"
                : $"Lv.{levels.Level}  (ATK {stats.AttackPower:0})";
            if (_stoneText != null && _shownStones != ManaStoneWallet.Stones)
            {
                _shownStones = ManaStoneWallet.Stones;
                _stoneText.text = _shownStones.ToString("N0");
            }
            if (_shownGold != GoldWallet.Gold)
            {
                _shownGold = GoldWallet.Gold;
                _goldText.text = _shownGold.ToString("N0");
            }

            // 상태 안내 한 줄(체력 막대 위) - 방향 고르는 중이거나 묶였을 때만.
            _skillText.text = _player.AimingItem.HasValue
                ? Loc.F("<color=#FFD27F>[아이템] {0} - 방향키로 방향 선택 (같은 키: 취소)</color>", ItemInfo.Name(_player.AimingItem.Value))
                : _player.RootedTurns > 0
                ? Loc.T("<color=#D9B3FF>거미줄에 묶임! 이동·대시 불가 (공격·E·Space 가능)</color>")
                : _player.IsConfused
                ? Loc.T("<color=#D9A0FF>[환각·혼란]</color>")
                : _player.IsHallucinating
                ? Loc.T("<color=#D9A0FF>[환각]</color>")
                : _player.IsAimingDash
                    ? Loc.T("<color=#7FD4FF>[Q] 대시 - 방향키로 방향 선택 (Q: 취소)</color>")
                    : string.Empty;
            RefreshSkillSlots();

            RefreshTarget();
            RefreshGimmickGauges();
            RefreshQuestTracker();

            if (_statPanel.Root.activeSelf)
                RefreshStatPanels();
        }

        private void HandleStatPanelToggle()
        {
            if (PauseMenu.BlocksInput || OptionsPanel.BlocksInput || NpcDialogUI.BlocksInput || InventoryUI.IsOpen || GachaReveal.BlocksInput)
                return; // 다른 창 뒤에서 능력치 창이 몰래 열리고 닫히지 않게
            var toggle = GameInput.Down(Key.Tab);

            if (GameInput.PointerDown &&
                RectTransformUtility.RectangleContainsScreenPoint(_statButtonRect, GameInput.PointerPosition, null))
                toggle = true;

            if (!toggle)
                return;

            var open = !_statPanel.Root.activeSelf;
            if (open && TutorialStage.Active && Tutorial.BlocksAct(Tutorial.Act.Stats, out var why))
            {
                ShowMessage(why); // 튜토리얼 - 아직 능력치 창 차례가 아니다(닫는 건 언제든)
                return;
            }
            _statPanel.Root.SetActive(open);
            if (open)
            {
                _statPanel.ResetScroll();
                _ownedRelicPanel.ResetScroll();
                RefreshStatPanels();
            }
            else
                _ownedRelicPanel.Root.SetActive(false);
        }

        private void HandleStatPanelScroll()
        {
            if (!_statPanel.Root.activeSelf || PauseMenu.BlocksInput)
                return;
            var mouse = Pointer.current;
            _statPanel.HandleMouse(mouse);
            if (_ownedRelicPanel.Root.activeSelf)
                _ownedRelicPanel.HandleMouse(mouse);
        }

        private const float StatPanelTop = ActionBarLayout.TopBarHeight + 8f;
        private const float StatPanelBottomMargin = ActionBarLayout.BottomAreaHeight + 8f;

        /// <summary>상태창 글과 유물 패널을 같이 갱신 - 유물 패널은 유물이 있을 때만. 높이는 글 길이에 맞추되
        /// 화면 아래를 넘으면 거기서 멈추고 스크롤바가 생긴다.</summary>
        private void RefreshStatPanels()
        {
            // 캔버스 높이는 화면 비율에 따라 720이 아닐 수 있다(ScaleWithScreenSize, 너비 기준).
            var canvasHeight = _canvasRect.rect.height > 200f ? _canvasRect.rect.height : 720f;
            var maxHeight = canvasHeight - StatPanelTop - StatPanelBottomMargin;

            _statPanel.SetText(BuildStatText(), maxHeight);

            var hasRelics = Relics.OwnedCount > 0 || Curses.ActiveDeals.Count > 0; // 오른쪽 칸 = 저주 계약(위) + 유물
            if (_ownedRelicPanel.Root.activeSelf != hasRelics)
                _ownedRelicPanel.Root.SetActive(hasRelics);
            if (hasRelics)
                _ownedRelicPanel.SetText(BuildRelicText(), maxHeight);
        }

        internal static string BuildRelicText()
        {
            var sb = new System.Text.StringBuilder();
            // 그림자 거래상 계약 - 맨 위(이번 시도 동안, 죽거나 층을 넘기면 풀린다)
            var deals = Curses.ActiveDeals;
            if (deals.Count > 0)
            {
                sb.AppendLine(Loc.F("<b><color=#C890FF>[거래 {0}개]</color></b>  <size=12><color=#9AA0AA>죽거나 층을 넘기면 풀린다</color></size>", deals.Count));
                foreach (var d in deals)
                {
                    sb.AppendLine($"<color=#C890FF>{d.Name}</color>");
                    sb.AppendLine(Loc.F("<size=12>   <color=#FF8080>대가: {0}</color>  <color=#8CE08C>얻은 것: {1}</color></size>", Curses.CostText(d), d.Gain));
                }
                if (Relics.OwnedCount == 0)
                    return sb.ToString().TrimEnd();
                sb.AppendLine();
            }
            sb.AppendLine(Loc.F("<b><color=#E8A0FF>[유물 {0}개]</color></b>", Relics.OwnedCount));
            foreach (var r in Relics.OwnedRelics())
            {
                var color = Relics.IsBossRelic(r) ? "#FF9A80" : Relics.IsHiddenRelic(r) ? "#7FE0D8" : "#E8C8FF";
                sb.AppendLine($"<color={color}>{Relics.Name(r)}</color>");
                sb.AppendLine($"<size=12>   {Relics.Description(r)}</size>");
            }
            return sb.ToString().TrimEnd();
        }

        private static string FormatBonus(float rate) =>
            rate >= 0f ? $"+{rate * 100f:0.#}%" : $"<color=#FF7070>{rate * 100f:0.#}%</color>";

        private string BuildStatText() => BuildStatText(_player.Stats, _player.Levels);

        /// <summary>상태창 글 - 로비 Tab 창(LobbyStatPanel)은 던전에 들어가면 시작할 스탯(PlayerActor.CreateStartStats)으로 부른다.</summary>
        internal static string BuildStatText(CharacterStats s, LevelSystem levels)
        {
            var sb = new System.Text.StringBuilder();

            sb.AppendLine(Loc.T("<b><color=#FFD966>[기본]</color></b>"));
            var title = Achievements.EquippedTitle;
            sb.AppendLine(title != null ? Loc.F("칭호  「{0}」  ({1})", title.Title, title.EffectText) : Loc.T("칭호  없음 (로비 업적 창에서 장착)"));
            sb.AppendLine(levels.IsMaxLevel ? Loc.F("레벨  Lv.{0}  (MAX)", levels.Level) : Loc.F("레벨  Lv.{0}  (EXP {1}/{2})", levels.Level, levels.Exp, levels.ExpToNext));
            sb.AppendLine(Loc.F("체력  {0:0} / {1:0}  (장비·영약 {2:0})", ShownHealthPair(s.CurrentHealth, s.MaxHealth).shown, ShownHealthPair(s.CurrentHealth, s.MaxHealth).max, s.FixedMaxHealth)); // 11-20 체력 1 높게 보이던 버그와 같은 원인
            sb.AppendLine(Loc.F("공격력  {0:0.#}  (장비·영약 {1:0.#})", s.AttackPower, s.FixedAttack));
            sb.AppendLine(Loc.F("치명타  {0:0.#}%  (피해 {1:0.#}%)", s.EffectiveCriticalChance * 100f, s.CriticalDamageMultiplier * 100f));
            if (s.CriticalChanceRate > CharacterStats.MaxCriticalChance)
                sb.AppendLine(Loc.F("   초과 치명타 {0:0.#}%p → 피해로 전환", (s.CriticalChanceRate - CharacterStats.MaxCriticalChance) * 100f));

            sb.AppendLine();
            sb.AppendLine(Loc.T("<b><color=#7FE0A0>[특수]</color></b>"));
            var reduction = Mathf.Clamp(s.DamageReductionRate, -CharacterStats.MaxDamageReduction, CharacterStats.MaxDamageReduction);
            sb.AppendLine(reduction >= 0f
                ? Loc.F("받는 피해  -{0:0.#}%  (최대 {1:0}%)", reduction * 100f, CharacterStats.MaxDamageReduction * 100f)
                : Loc.F("받는 피해  <color=#FF7070>+{0:0.#}%</color>", -reduction * 100f));
            sb.AppendLine(Loc.F("흡혈  {0:0.#}%{1}", s.EffectiveLifeSteal * 100f, (s.LifeStealRate >= Relics.LifeStealCap ? Loc.T(" (최대)") : "")));
            sb.AppendLine(Loc.F("수호막  방마다 {0:0.#}%  (≈{1:0.#} HP)", s.RoomShieldCardRate * 100f, s.MaxHealth * s.RoomShieldCardRate));
            sb.AppendLine(Loc.F("처치 회복  {0:0.#}%  (≈{1:0.#} HP)", s.EffectiveKillHeal * 100f, s.MaxHealth * s.EffectiveKillHeal));

            sb.AppendLine();
            sb.AppendLine(Loc.T("<b><color=#FFE680>[경제]</color></b>"));
            sb.AppendLine(Loc.F("경험치  {0}", FormatBonus(s.EffectiveExpBonus)));
            sb.AppendLine(Loc.F("골드  {0}", FormatBonus(s.EffectiveGoldBonus)));
            sb.AppendLine(Loc.F("보유 골드  {0}", GoldWallet.Gold));

            sb.AppendLine();
            sb.AppendLine(Loc.T("<b><color=#8FB8FF>[장비]</color></b>"));
            foreach (ItemSlot slot in Enum.GetValues(typeof(ItemSlot)))
            {
                var grade = EquipmentWallet.GetEquipped(slot);
                var baseName = EquipmentData.Templates[slot].BaseName;
                if (!grade.HasValue)
                {
                    sb.AppendLine(Loc.F("{0}  (미장착)", baseName));
                    continue;
                }

                sb.AppendLine(EquipmentData.Colorize(grade.Value, EquipmentData.DisplayName(slot, grade.Value) + EquipmentEnhance.Suffix(slot))); // + 강화 단계(영원은 무지개 글자)
                var tier = EquipmentEffects.TierOf(grade.Value);
                for (var t = 1; t <= tier; t++)
                    sb.AppendLine($"   <size=12>{EquipmentEffects.Name(slot, t)}: {EquipmentEffects.Description(slot, t)}</size>");
            }
            if (EquipmentEffects.HasMemorySet)
                sb.AppendLine(Loc.F("<color=#7FE0D8>세트 효과 「{0}」</color>  <size=12>{1}</size>", EquipmentEffects.MemorySetName, EquipmentEffects.MemorySetDescription));

            return sb.ToString().TrimEnd();
        }

        private void RefreshTarget()
        {
            var visible = _target != null && !_target.Stats.IsDead;
            if (_targetPanel.activeSelf != visible)
                _targetPanel.SetActive(visible);
            if (!visible)
                return;

            var stats = _target.Stats;
            var ratio = stats.MaxHealth > 0f ? Mathf.Clamp01(stats.CurrentHealth / stats.MaxHealth) : 0f;
            _targetFill.anchorMax = new Vector2(ratio, 1f);
            _targetFillImage.color = _target.IsBoss ? new Color(0.85f, 0.35f, 0.1f) : new Color(0.75f, 0.15f, 0.15f);
            _targetText.text = $"{_target.DisplayName}  HP {ShownHealthPair(stats.CurrentHealth, stats.MaxHealth).shown:0}/{ShownHealthPair(stats.CurrentHealth, stats.MaxHealth).max:0}  (ATK {stats.AttackPower:0})";
        }

        private void RefreshGimmickGauges()
        {
            var timers = Room != null && !AutoPlayActive ? Room.HudTimers() : null;
            var count = timers?.Count ?? 0;
            var top = ActionBarLayout.TopBarHeight + 8f + 34f + 4f; // 타겟 체력바(높이 34) 자리 아래 - 체력바가 숨어 있어도 자리는 비워 둔다
            while (_gimmickBars.Count < count)
            {
                var bar = new GimmickGauge(_canvasRect, 300f);
                bar.Rect.anchoredPosition = new Vector2(0f, -(top + _gimmickBars.Count * (GaugeHeight + GaugeGap)));
                bar.Rect.SetSiblingIndex(_bannerGo.transform.GetSiblingIndex()); // 배너·선택 창보다 아래 층
                _gimmickBars.Add(bar);
            }
            for (var i = 0; i < _gimmickBars.Count; i++)
            {
                var bar = _gimmickBars[i];
                var visible = i < count;
                if (bar.Rect.gameObject.activeSelf != visible)
                {
                    bar.Rect.gameObject.SetActive(visible);
                    bar.ResetFill();
                }
                if (!visible)
                    continue;
                var t = timers[i];
                bar.Set(t.Icon, t.Fill, t.Steps, t.Buff ? GaugeBuffColor : t.Danger ? GaugeDangerColor : GaugeColor, t.Danger);
            }
            var bannerY = -(top + 4f + count * (GaugeHeight + GaugeGap));
            if (_bannerRect.anchoredPosition.y != bannerY)
                _bannerRect.anchoredPosition = new Vector2(0f, bannerY);
        }

        public void RefreshProgress(int stage, int roomNumber, int roomCount, int loopCount)
        {
            // 시도 횟수는 이 스테이지 누적(로비 왕복 포함) - 반복 보상 감소가 이 숫자로 정해진다.
            if (TutorialStage.Active)
            {
                _progressText.text = Loc.F("튜토리얼   방 {0}/{1}", roomNumber, roomCount);
                return;
            }
            if (Endless.Active)
            {
                _progressText.text = Loc.F("무한 {0}층 · 보스 {1}   방 {2}/{3}   최고 {4}층", Endless.Floor, BossBrain.BossName(Endless.CurrentBoss),
                    roomNumber, roomCount, Mathf.Max(Endless.Best, Endless.Floor));
                return;
            }
            var reward = StageProgress.RepeatRewardMultiplier;
            var rewardText = reward < 0.999f ? Loc.F("   보상 {0:0}%", reward * 100f) : string.Empty;
            // 11-20 UI 개선: "Stage 10/10 Room 1/11" 영어·한국어 섞임 → 한국어("층"·"방"). 다른 언어 번역은 그대로
            _progressText.text = Loc.F("{0}/{1}층   방 {2}/{3}   시도 {4}{5}", stage, StageProgress.MaxStage, roomNumber, roomCount, StageProgress.AttemptsThisStage, rewardText);
        }

        /// <summary>화면 위쪽 배너로 짧은 안내(방 이벤트 결과, 보스 소환 등).</summary>
        public void ShowMessage(string message) => ShowBanner(message);

        /// <summary>화면에 보일 체력 - 올림(0.4 남았는데 반올림으로 "0"이 떠서 살아 있는데 죽은 것처럼 보이던 문제). 살아 있으면 최소 1.</summary>
        private static float ShownHealth(float health) => health > 0f ? Mathf.Max(1f, Mathf.Ceil(health - 0.001f)) : 0f;

        /// <summary>11-20 버그(사용자 "체력 1 높은 버그"): 현재 체력은 올림(ShownHealth), 최대 체력은 반올림({0:0})이라 체력이 꽉 찬 듯 소수점이
        /// 남으면 "2205 / 2204"처럼 현재가 최대보다 1 크게 보였다. 최대도 같은 올림으로 맞추고, 현재는 최대를 넘지 않게.</summary>
        private static (float shown, float max) ShownHealthPair(float health, float maxHealth)
        {
            var max = ShownHealth(maxHealth);
            return (Mathf.Min(ShownHealth(health), max), max);
        }

        public void ShowLoopResetBanner(int startRoom) => ShowBanner(Loc.F("스탯은 그대로! {0}부터 다시.", RoomMapView.RoomLabel(startRoom, _roomCount)));

        private int _bannerFrame = -1;

        /// <summary>같은 프레임에 안내가 여러 개 오면(방 클리어 "출구가 열렸다" + 의뢰 완료 등) 덮어쓰지 않고 줄을 늘려 같이 보여준다.</summary>
        private void ShowBanner(string message)
        {
            if (_bannerGo.activeSelf && _bannerFrame == Time.frameCount)
                message = _bannerText.text + "\n" + message;
            _bannerFrame = Time.frameCount;
            var lines = message.Split('\n').Length;
            var rect = (RectTransform)_bannerGo.transform;
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, 44f + (lines - 1) * 22f);

            _bannerText.text = message;
            _bannerGo.SetActive(true);

            if (_bannerRoutine != null)
                StopCoroutine(_bannerRoutine);
            _bannerRoutine = StartCoroutine(HideBannerAfter(2.5f));
        }

        private IEnumerator HideBannerAfter(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            _bannerGo.SetActive(false);
            _bannerRoutine = null;
        }

        /// <summary>LoopManager.OnBossDefeated가 호출 - stage는 "방금 깬" 스테이지 번호(이미
        /// StageProgress는 다음 스테이지로 올라간 뒤라서, 메시지에는 방금 깬 번호를 그대로 보여준다).
        /// Enter를 누르면 onContinue(로비 이동)가 실행된다.</summary>
        public void ShowStageClear(int stage, Action onContinue)
        {
            _onStageClearContinue = onContinue;

            _victoryText.text = stage >= StageProgress.MaxStage
                ? Loc.F("{0}층 클리어! 마지막 벽까지 뚫었다!\n[Enter] 로비로 이동", stage)
                : Loc.F("{0}층 클리어!\n[Enter] 로비로 이동 (다음 층 도전 가능)", stage);

            _victoryPanel.SetActive(true);
        }

        /// <summary>무한 모드 층 돌파·판 끝 창 - 스테이지 클리어 창을 글만 바꿔 쓴다(Enter = onContinue, 레벨업 카드가 남았으면 카드부터).</summary>
        public void ShowFloorClear(string text, Action onContinue)
        {
            _onStageClearContinue = onContinue;
            _victoryText.text = text;
            _victoryPanel.SetActive(true);
        }

        /// <summary>무한 모드 사망 - 본편처럼 죽는 순간 연출 뒤에 결과 창(이어하기 없음).</summary>
        public void ShowEndlessDeath(string text, Action onContinue)
        {
            if (AutoPlayActive || DamagePopup.Suppressed)
                ShowFloorClear(text, onContinue);
            else
                StartCoroutine(DeathSequence(() => ShowFloorClear(text, onContinue)));
        }

        /// <summary>LoopManager.OnPlayerDied가 호출 - 선택 전까지는 RoomController.IsInputLocked가
        /// 이미 켜져 있어서 플레이어가 움직일 수 없다.</summary>
        public void ShowDeathChoice(Action<int> onContinue, Action onLobby, int goldPenalty, IReadOnlyList<RoomDefinition> rooms, int defaultRoom,
            bool bossRoom = false)
        {
            LastDeathGoldPenalty = goldPenalty;
            if (AutoPlayActive || DamagePopup.Suppressed)
            {
                OpenDeathPanel(onContinue, onLobby, goldPenalty, rooms, defaultRoom, bossRoom);
                return;
            }
            // 죽는 순간 연출 뒤에 창을 연다(10-25 테스터 "사망 인지가 힘들다" - 예전엔 맞는 순간 창이 바로 떠서 뭐에 죽었는지 못 봤다)
            // 연출 → 사망 원인·데스 패널티 창 → 방 고르기(10-27 사용자 - 원인은 방 고르기와 분리)
            StartCoroutine(DeathSequence(() => ShowDeathCause(goldPenalty, () => OpenDeathPanel(onContinue, onLobby, goldPenalty, rooms, defaultRoom, bossRoom))));
        }

        // ---- 사망 연출 "리플레이 → 시간 되감기"(10-25 사용자): 맞는 순간 붉은 번쩍임·흔들림·피 튀김 + 느린 화면(녹화는 이어서) →
        // 세상이 멈추고 죽기 직전 장면을 느리게 다시 틀어 준다(위아래 검은 띠 + REPLAY) → 그 장면을 거꾸로 빠르게 감으며 화면이 세피아로 바래고
        // 가운데 금장 시계 바늘이 거꾸로 돌며 금빛 고리가 빨려 든다 + "시간이 되감긴다..." → 사망 창. Enter·Space·클릭이면 바로 사망 창.
        // 녹화가 모자라면(방에 막 들어와 죽음 등) 리플레이 없이 되감기만.
        private const float ImpactSeconds = 0.45f;
        private const float ReplaySeconds = 1.3f;      // 녹화의 마지막 이만큼을
        private const float ReplaySpeed = 0.6f;        // 이 속도로 앞으로
        private const float ReplayHoldSeconds = 0.3f;  // 마지막 장면(맞는 순간)에서 잠깐 멈춤
        private const float RewindSeconds = 1.0f;      // 녹화 전체를 거꾸로
        private const float RewindOutroSeconds = 0.35f;
        private const int RewindRingCount = 3;
        private const float ClockRewindTurns = 3f; // 되감기 동안 분침이 거꾸로 도는 바퀴 수(그 뒤 사망 수 시각에 멈춤)
        private static readonly Color RewindGold = new Color(1f, 0.85f, 0.45f);
        private static readonly Color SepiaTint = new Color(1f, 0.86f, 0.66f);
        private DeathReplay _replay;
        private GameObject _deathOverlay;
        private RawImage _replayImage;
        private GameObject _replayBars;
        private Text _replayLabel;
        private Image _deathShade, _rewindClock;
        private RectTransform _clockRect, _minuteHand, _hourHand;
        private readonly Image[] _rewindRings = new Image[RewindRingCount];
        private Text _deathTitle;
        private Text _deathTitleText; // 사망 창 제목(사망 원인 대사)
        private bool _deathSlowMo;
        private float _deathStartTime;
        private const float DeathSkipGuardSeconds = 0.4f; // 죽은 턴에 누른 키(Space 대기 등)가 곧바로 건너뛰기로 읽히지 않게

        private IEnumerator DeathSequence(Action open)
        {
            EnsureDeathOverlay();
            _deathStartTime = Time.unscaledTime;
            _deathSlowMo = true;
            Time.timeScale = 0.3f;
            ScreenFlash.Play(new Color(1f, 0.1f, 0.08f), 0.45f, 0.5f);
            CameraShake.Shake(0.5f, 0.6f);
            SfxPlayer.Play(Sfx.Hurt);
            SfxPlayer.PlayPitched(Sfx.Slam, 0.55f);
            if (_player != null)
            {
                var pos = _player.transform.position;
                DeathBurst.Spawn(pos, new Color(0.85f, 0.08f, 0.1f), 30, GridConstants.CellSize * 3f, GridConstants.CellSize * 0.18f);
                var body = _player.GetComponentInChildren<SpriteRenderer>();
                if (body != null)
                    DeathBurst.SpawnGhost(body.sprite, pos, GridConstants.CellSize * 1.2f, new Color(1f, 0.25f, 0.25f, 0.8f));
            }
            // 1) 맞는 순간 - 녹화는 이어서(쓰러지는 장면까지 리플레이에 담기게)
            for (var t = 0f; t < ImpactSeconds; t += Time.unscaledDeltaTime)
            {
                if (SkipDeathPressed())
                {
                    FinishDeathSequence(open);
                    yield break;
                }
                yield return null;
            }
            _replay.Recording = false;
            Time.timeScale = 0f; // 리플레이·되감기 동안 세상은 멈춤
            _deathOverlay.SetActive(true);
            _deathOverlay.transform.SetAsLastSibling();
            ResetRewindVisuals();
            var frames = _replay.Count;
            var hasReplay = frames >= 12;
            if (hasReplay)
            {
                PlaceReplayImage(_replay.ViewportRect);
                _replayImage.gameObject.SetActive(true);
                _replayBars.SetActive(true);
                _replayImage.color = Color.white;

                // 2) 리플레이 - 마지막 ReplaySeconds를 느리게 앞으로
                var first = Mathf.Max(0, frames - Mathf.RoundToInt(ReplaySeconds * 30f));
                var span = frames - 1 - first;
                var play = span / 30f / ReplaySpeed;
                for (var t = 0f; t < play + ReplayHoldSeconds; t += Time.unscaledDeltaTime)
                {
                    if (SkipDeathPressed())
                    {
                        FinishDeathSequence(open);
                        yield break;
                    }
                    var k = Mathf.Clamp01(t / Mathf.Max(0.01f, play));
                    _replayImage.texture = _replay.Frame(first + Mathf.RoundToInt(span * k));
                    _replayLabel.color = new Color(1f, 0.3f, 0.3f, Mathf.Repeat(t, 0.8f) < 0.55f ? 1f : 0.35f);
                    yield return null;
                }
                _replayBars.SetActive(false);
            }

            // 3) 되감기 - 녹화 전체를 거꾸로 빠르게 + 세피아 + 거꾸로 도는 시계
            // 시계는 누적 사망 수를 가리킨다(10-26 사용자) - 한 번 죽을 때마다 1분: 75번이면 1시 15분. 되감기 동안 바늘이 거꾸로 돌다가
            // 감속하며 그 시각에 멈춘다. 각도는 위(12시)가 0, 양수 = 반시계(거꾸로).
            var deaths = LoopRecord.TotalDeaths;
            var minuteTarget = -(deaths % 60) * 6f;
            var hourTarget = -((deaths / 60) % 12 * 30f + (deaths % 60) * 0.5f);
            var minute = minuteTarget;
            var hour = hourTarget;
            var nextTick = 0.05f;
            var tick = 0;
            var total = RewindSeconds + RewindOutroSeconds;
            for (var t = 0f; t < total; t += Time.unscaledDeltaTime)
            {
                if (SkipDeathPressed())
                    break;
                var k = Mathf.Clamp01(t / RewindSeconds);
                var appear = Mathf.Clamp01(t / 0.3f);
                var outro = Mathf.Clamp01((total - t) / RewindOutroSeconds);
                if (hasReplay)
                {
                    // 처음엔 천천히, 점점 빨라지며 감긴다
                    var back = k * k;
                    _replayImage.texture = _replay.Frame(Mathf.RoundToInt((frames - 1) * (1f - back)));
                    var sepia = Color.Lerp(Color.white, SepiaTint, appear);
                    _replayImage.color = new Color(sepia.r, sepia.g, sepia.b, outro);
                }
                _deathShade.color = new Color(0.32f, 0.26f, 0.18f, (hasReplay ? 0.38f : 0.62f) * appear * outro);

                var pop = 1f - (1f - appear) * (1f - appear);
                var s = Mathf.Lerp(0.6f, 1f, pop) * (1f + 0.04f * Mathf.Sin(t * 20f) * appear);
                _clockRect.localScale = new Vector3(s, s, 1f);
                var a = appear * outro;
                _rewindClock.color = new Color(1f, 1f, 1f, a);
                // 처음엔 빠르게 거꾸로, 끝에 갈수록 느려지며 사망 수 시각에 닿는다
                var settle = 1f - Mathf.Clamp01(t / RewindSeconds);
                settle = settle * settle * settle;
                minute = minuteTarget - ClockRewindTurns * 360f * settle;
                hour = hourTarget - ClockRewindTurns * 30f * settle;
                _minuteHand.localEulerAngles = new Vector3(0f, 0f, minute); // 양수 = 반시계(거꾸로)
                _hourHand.localEulerAngles = new Vector3(0f, 0f, hour);
                _minuteHand.GetComponent<Image>().color = new Color(RewindGold.r, RewindGold.g, RewindGold.b, a);
                _hourHand.GetComponent<Image>().color = new Color(RewindGold.r * 0.85f, RewindGold.g * 0.85f, RewindGold.b * 0.85f, a);

                // 금빛 고리 - 바깥에서 시계로 빨려 들어간다(차례로 반복)
                for (var i = 0; i < RewindRingCount; i++)
                {
                    var ring = _rewindRings[i];
                    var cycle = t / 0.55f - i / (float)RewindRingCount;
                    if (cycle < 0f)
                    {
                        ring.color = Color.clear;
                        continue;
                    }
                    var phase = Mathf.Repeat(cycle, 1f);
                    var rs = Mathf.Lerp(4.5f, 0.9f, phase * phase);
                    ring.rectTransform.localScale = new Vector3(rs, rs, 1f);
                    ring.color = new Color(RewindGold.r, RewindGold.g, RewindGold.b, 0.55f * Mathf.Sin(phase * Mathf.PI) * outro);
                }

                // 째깍 소리 - 점점 빠르고 낮게
                if (t >= nextTick && tick < 6)
                {
                    SfxPlayer.PlayPitched(Sfx.GradeUp, 1.1f - tick * 0.12f);
                    tick++;
                    nextTick += Mathf.Lerp(0.22f, 0.1f, k);
                }

                _deathTitle.color = new Color(RewindGold.r, RewindGold.g, RewindGold.b, Mathf.Clamp01((t - 0.2f) / 0.35f) * outro);
                yield return null;
            }
            FinishDeathSequence(open);
        }

        private void FinishDeathSequence(Action open)
        {
            EndDeathSlowMo();
            _replay.Recording = true;
            _replay.Clear(); // 다음 리플레이에 이번 장면이 섞이지 않게
            _deathOverlay.SetActive(false);
            open();
        }

        /// <summary>리플레이·되감기를 건너뛰고 바로 사망 창(누른 그 프레임은 사망 창이 입력을 안 받는다 - _mapChoiceOpenedFrame).</summary>
        private bool SkipDeathPressed()
        {
            if (Time.unscaledTime - _deathStartTime < DeathSkipGuardSeconds || NpcDialogUI.BlocksInput || StoryRunner.BlocksInput)
                return false; // 대사를 넘기는 키로 사망 연출까지 건너뛰지 않게
            if (GameInput.Down(Key.Enter) || GameInput.Down(Key.Space))
                return true;
            var pointer = Pointer.current;
            return pointer != null && pointer.press.wasPressedThisFrame;
        }

        private void EndDeathSlowMo()
        {
            if (!_deathSlowMo)
                return;
            _deathSlowMo = false;
            Time.timeScale = 1f;
        }

        private void ResetRewindVisuals()
        {
            _replayImage.gameObject.SetActive(false);
            _replayBars.SetActive(false);
            _deathShade.color = Color.clear;
            _rewindClock.color = Color.clear;
            _minuteHand.GetComponent<Image>().color = Color.clear;
            _hourHand.GetComponent<Image>().color = Color.clear;
            foreach (var ring in _rewindRings)
                ring.color = Color.clear;
            _deathTitle.color = Color.clear;
        }

        /// <summary>리플레이 그림을 녹화 때 카메라가 그리던 자리(HUD 띠를 뺀 가운데)에 그대로 - 복사본은 화면 전체라 그 부분만 잘라서(uvRect).</summary>
        private void PlaceReplayImage(Rect viewport)
        {
            var rect = _replayImage.rectTransform;
            rect.anchorMin = new Vector2(viewport.xMin, viewport.yMin);
            rect.anchorMax = new Vector2(viewport.xMax, viewport.yMax);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _replayImage.uvRect = viewport;
        }

        private void EnsureDeathOverlay()
        {
            if (_deathOverlay != null)
                return;
            _deathOverlay = new GameObject("DeathOverlay", typeof(RectTransform));
            _deathOverlay.transform.SetParent(_canvasRect, false);
            HudUi.Stretch((RectTransform)_deathOverlay.transform, 0f);

            var replayGo = new GameObject("Replay", typeof(RectTransform));
            replayGo.transform.SetParent(_deathOverlay.transform, false);
            _replayImage = replayGo.AddComponent<RawImage>();
            _replayImage.raycastTarget = false;
            // 리플레이 띠 - 영화처럼 위아래 검은 띠 + 왼쪽 위 깜빡이는 REPLAY
            _replayBars = new GameObject("ReplayBars", typeof(RectTransform));
            _replayBars.transform.SetParent(replayGo.transform, false);
            HudUi.Stretch((RectTransform)_replayBars.transform, 0f);
            foreach (var top in new[] { true, false })
            {
                var bar = HudUi.CreateImage(_replayBars.transform, "Bar", new Color(0f, 0f, 0f, 0.85f)).rectTransform;
                bar.anchorMin = new Vector2(0f, top ? 1f : 0f);
                bar.anchorMax = new Vector2(1f, top ? 1f : 0f);
                bar.pivot = new Vector2(0.5f, top ? 1f : 0f);
                bar.sizeDelta = new Vector2(0f, 34f);
                bar.anchoredPosition = Vector2.zero;
            }
            _replayLabel = HudUi.CreateText(_replayBars.transform, "ReplayLabel", 18, TextAnchor.MiddleLeft);
            var label = _replayLabel.rectTransform;
            label.anchorMin = label.anchorMax = new Vector2(0f, 1f);
            label.pivot = new Vector2(0f, 1f);
            label.sizeDelta = new Vector2(240f, 34f);
            label.anchoredPosition = new Vector2(16f, 0f);
            _replayLabel.fontStyle = FontStyle.Bold;
            _replayLabel.text = "● REPLAY";

            _deathShade = HudUi.CreateImage(_deathOverlay.transform, "Shade", Color.clear);
            HudUi.Stretch(_deathShade.rectTransform, 0f);
            _deathShade.raycastTarget = false;

            var ringSprite = PixelUi.Get("UI/Common/RewindRing");
            for (var i = 0; i < RewindRingCount; i++)
            {
                var ring = HudUi.CreateImage(_deathOverlay.transform, "RewindRing", Color.clear);
                ring.sprite = ringSprite;
                var rr = ring.rectTransform;
                rr.anchorMin = rr.anchorMax = new Vector2(0.5f, 0.5f);
                rr.sizeDelta = new Vector2(192f, 192f); // 시계(192)와 같은 크기에서 빨려 든다
                rr.anchoredPosition = new Vector2(0f, 20f);
                ring.raycastTarget = false;
                _rewindRings[i] = ring;
            }

            _rewindClock = HudUi.CreateImage(_deathOverlay.transform, "RewindClock", Color.clear);
            _rewindClock.sprite = PixelUi.Get("UI/Common/RewindClock");
            _clockRect = _rewindClock.rectTransform;
            _clockRect.anchorMin = _clockRect.anchorMax = new Vector2(0.5f, 0.5f);
            _clockRect.sizeDelta = new Vector2(192f, 192f); // 96px × 2(로마 숫자 시계, 10-26)
            _clockRect.anchoredPosition = new Vector2(0f, 20f);
            _hourHand = CreateClockHand("HourHand", 8f, 42f);
            _minuteHand = CreateClockHand("MinuteHand", 6f, 60f);

            _deathTitle = HudUi.CreateText(_deathOverlay.transform, "Title", 22, TextAnchor.MiddleCenter);
            var title = _deathTitle.rectTransform;
            title.anchorMin = title.anchorMax = new Vector2(0.5f, 0.5f);
            title.sizeDelta = new Vector2(600f, 40f);
            title.anchoredPosition = new Vector2(0f, -100f); // 커진 시계(192) 아래
            _deathTitle.text = Loc.T("시간이 되감긴다...");
            var outline = _deathTitle.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            outline.effectDistance = new Vector2(2f, -2f);
            _deathOverlay.SetActive(false);
        }

        /// <summary>시계 바늘 - 아래 끝(pivot)이 시계 가운데에 오는 막대. 돌리면 가운데를 축으로 돈다.</summary>
        private RectTransform CreateClockHand(string name, float width, float length)
        {
            var hand = HudUi.CreateImage(_clockRect, name, Color.clear).rectTransform;
            hand.anchorMin = hand.anchorMax = new Vector2(0.5f, 0.5f);
            hand.pivot = new Vector2(0.5f, 0f);
            hand.sizeDelta = new Vector2(width, length);
            hand.anchoredPosition = Vector2.zero;
            hand.GetComponent<Image>().raycastTarget = false;
            return hand;
        }

        private void OpenDeathPanel(Action<int> onContinue, Action onLobby, int goldPenalty, IReadOnlyList<RoomDefinition> rooms, int defaultRoom,
            bool bossRoom)
        {
            _mapChoiceOpenedFrame = Time.frameCount;
            _deathTitleText.text = Loc.T("어디서 다시 시작할까?"); // 사망 원인·데스 패널티는 그 앞 창(ShowDeathCause)에서
            _deathTipText.text = Loc.F("<color=#C8B88A>시간지기 노인의 한마디</color>  \"{0}\"", LobbyGuide.DeathTip(bossRoom));
            _onContinueAfterDeath = onContinue;
            _roomCount = rooms.Count;
            _roomMap ??= new RoomMapView(_deathPanel.transform, rooms.Count);
            _roomMap.Show(_deathPanel.transform, new Vector2(0f, -18f + DeathTipHeight * 0.5f), rooms, defaultRoom); // 아래 조언 줄만큼 늘어난 패널 보정
            _onReturnToLobby = onLobby;
            _deathPenaltyText.text = string.Empty;
            _deathPanel.SetActive(true);
        }

        // ---- 사망 원인 창(10-27 사용자) - 사망 연출이 끝나면 먼저 "무엇에 죽었는지"와 데스 패널티를 보여 주고, 넘기면 방 고르기 ----
        private GameObject _deathCausePanel;
        private Text _deathCauseText, _deathCausePenalty;
        private Action _afterDeathCause;
        private int _deathCauseOpenedFrame = -1;

        private void ShowDeathCause(int goldPenalty, Action next)
        {
            _deathCauseText.text = DeathCause.Line;
            _deathCausePenalty.text = goldPenalty > 0
                ? Loc.F("데스 패널티: 골드 -{0} (이번 시도 획득분의 {1:0}%)", goldPenalty, Relics.DeathPenaltyRate * 100f)
                : Loc.T("데스 패널티: 이번 시도에 번 골드 없음");
            _afterDeathCause = next;
            _deathCauseOpenedFrame = Time.frameCount;
            _deathCausePanel.SetActive(_pendingOptions == null);
        }

        /// <summary>Enter·Space·클릭으로 넘긴다. 레벨업 카드가 같이 떠 있으면 카드부터(그동안 숨김).</summary>
        private void HandleDeathCause()
        {
            if (_afterDeathCause == null)
                return;
            var visible = _pendingOptions == null;
            if (visible && !_deathCausePanel.activeSelf)
                _deathCauseOpenedFrame = Time.frameCount;
            _deathCausePanel.SetActive(visible);
            if (!visible || Time.frameCount <= _deathCauseOpenedFrame)
                return;
            if (!(GameInput.Down(Key.Enter) || GameInput.Down(Key.NumpadEnter) || GameInput.Down(Key.Space) || GameInput.PointerDown))
                return;
            var next = _afterDeathCause;
            _afterDeathCause = null;
            _deathCausePanel.SetActive(false);
            next();
            _mapChoiceOpenedFrame = Time.frameCount; // 넘긴 그 키가 방 고르기 확정으로 또 읽히지 않게
        }

        private void BuildDeathCausePanel(Transform parent)
        {
            _deathCausePanel = BuildOverlayPanel(parent, "DeathCausePanel", new Vector2(660f, 210f), active: false);
            _deathCauseText = CreateLabel(_deathCausePanel.transform, string.Empty, new Vector2(20f, -110f), new Vector2(-20f, -28f));
            _deathCauseText.alignment = TextAnchor.MiddleCenter;
            _deathCauseText.fontSize = 24;
            _deathCauseText.fontStyle = FontStyle.Bold;
            _deathCauseText.color = new Color(1f, 0.82f, 0.78f);
            _deathCausePenalty = CreateLabel(_deathCausePanel.transform, string.Empty, new Vector2(20f, -148f), new Vector2(-20f, -114f));
            _deathCausePenalty.alignment = TextAnchor.MiddleCenter;
            _deathCausePenalty.fontSize = 16;
            _deathCausePenalty.color = new Color(1f, 0.6f, 0.4f);
            var prompt = CreateLabel(_deathCausePanel.transform, Loc.T("[Enter/Space/클릭] 계속"), new Vector2(20f, -194f), new Vector2(-20f, -164f));
            prompt.alignment = TextAnchor.MiddleCenter;
            prompt.fontSize = 14;
            prompt.color = new Color(0.7f, 0.72f, 0.78f);
        }

        /// <summary>가장 최근 사망 때 잃은 골드 - 자동 플레이 봇 통계용.</summary>
        public int LastDeathGoldPenalty { get; private set; }

        /// <summary>그림(UI/Common/Card_등급)이 없을 때의 단색 - C 회색 / B 파랑 / A 보라 / S 호박.</summary>
        private static Color CardColor(UpgradeGrade grade) => grade switch
        {
            UpgradeGrade.B => new Color(0.3f, 0.5f, 0.9f, 0.25f),
            UpgradeGrade.A => new Color(0.6f, 0.4f, 0.95f, 0.25f),
            UpgradeGrade.S => new Color(1f, 0.65f, 0.25f, 0.28f),
            _ => new Color(1f, 1f, 1f, 0.15f),
        };

        /// <summary>등급 테두리 그림 위 기본 밝기 - 마우스를 올리면 흰색(원래 그림 색)으로 밝아진다(ClickedCard).</summary>
        private static readonly Color CardArtColor = new Color(0.86f, 0.86f, 0.86f, 1f);

        private void ShowUpgradeChoices(List<UpgradeOption> options)
        {
            foreach (Transform child in _upgradePanel.transform)
                Destroy(child.gameObject);
            _upgradeCards.Clear();

            _pendingOptions = options;
            _upgradeInputFromFrame = Time.frameCount + 1;

            for (var i = 0; i < options.Count; i++)
            {
                var option = options[i];

                var cardGo = new GameObject("Option_" + i, typeof(RectTransform));
                cardGo.transform.SetParent(_upgradePanel.transform, false);
                var rect = cardGo.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(540f, 70f); // 11-20: 400 → 540(긴 설명이 세 줄로 넘쳤다)
                rect.anchoredPosition = new Vector2(0f, 100f - i * 90f);

                var cardImage = cardGo.AddComponent<Image>();
                // 등급별 카드 테두리(10-23, 9-slice) - 없으면 예전 버튼 그림에 등급 색, 그것도 없으면 단색
                if (PixelUi.Slice(cardImage, $"Card_{option.Grade}"))
                    cardImage.color = CardArtColor;
                else
                    cardImage.color = PixelUi.Slice(cardImage, "Button") ? PixelUi.Tint(CardColor(option.Grade), 0.5f) : CardColor(option.Grade);
                _upgradeCards.Add((rect, cardImage, cardImage.color));

                var textGo = new GameObject("Text", typeof(RectTransform));
                textGo.transform.SetParent(cardGo.transform, false);
                var textRect = textGo.GetComponent<RectTransform>();
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.offsetMin = Vector2.zero;
                textRect.offsetMax = Vector2.zero;
                var text = textGo.AddComponent<Text>();
                text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                text.alignment = TextAnchor.MiddleCenter;
                text.fontSize = 15;
                text.color = Color.white;
                // 11-20 UI 개선: 이름은 굵고 크게, 설명은 한 단계 작고 연하게(두 줄이 같은 크기·색이라 한눈에 안 들어왔다)
                text.supportRichText = true;
                text.lineSpacing = 1.1f;
                text.text = $"<size=17><b>[{i + 1}] {option.Title}</b></size>\n<color=#D8DCE6>{option.Description}</color>";

                // 왼쪽에 카드 그림(16x16 도트 3배, 유물 창과 같게) - 그림이 있으면 글자를 오른쪽으로 민다.
                var sprite = option.Icon != null ? PixelUi.Get($"UI/Cards/Card_{option.Icon}") : null;
                if (sprite != null)
                {
                    var icon = HudUi.CreateImage(cardGo.transform, "Icon", Color.white);
                    icon.sprite = sprite;
                    var iconRect = icon.rectTransform;
                    iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 0.5f);
                    iconRect.pivot = new Vector2(0f, 0.5f);
                    iconRect.sizeDelta = new Vector2(48f, 48f);
                    iconRect.anchoredPosition = new Vector2(12f, 0f);
                    textRect.offsetMin = new Vector2(64f, 0f);
                }
            }

            _upgradePanel.SetActive(true);
        }

        // ===================== UI 생성 =====================

        private void BuildUI()
        {
            var canvasGo = new GameObject("HUDCanvas", typeof(RectTransform));
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand; // 16:9가 아닌 화면에서도 잘리지 않게
            canvasGo.AddComponent<GraphicRaycaster>();
            _canvasRect = canvasGo.GetComponent<RectTransform>();

            BuildStatusPanel(canvasGo.transform);
            BuildActionBar(canvasGo.transform);
            BuildTargetPanel(canvasGo.transform);
            BuildStatPanel(canvasGo.transform);
            _upgradePanel = BuildOverlayPanel(canvasGo.transform, "UpgradePanel", new Vector2(580f, 320f), active: false);
            BuildBanner(canvasGo.transform);
            BuildVictoryPanel(canvasGo.transform);
            BuildDeathPanel(canvasGo.transform);
            BuildDeathCausePanel(canvasGo.transform);
            BuildRoomSelectPanel(canvasGo.transform);
            _relicPanel = BuildOverlayPanel(canvasGo.transform, "RelicPanel", new Vector2(500f, 330f), active: false);
            canvasGo.AddComponent<InventoryUI>().Build(canvasGo.transform, _player);
            _replay = gameObject.AddComponent<DeathReplay>(); // 사망 리플레이용 녹화(최근 2초)
            BuildQuestTracker(canvasGo.transform);
            NpcDialogUI.Create();
        }

        // 왼쪽 위 의뢰 줄 - 던전 NPC "길 잃은 모험가"의 의뢰를 받았을 때만 보인다(RunQuest).
        private GameObject _questTracker;
        private Text _questText;

        private void BuildQuestTracker(Transform parent)
        {
            var bg = HudUi.CreateImage(parent, "QuestTracker", PanelColor);
            var rect = bg.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(340f, 30f);
            rect.anchoredPosition = new Vector2(12f, -(ActionBarLayout.TopBarHeight + 8f));
            _questTracker = bg.gameObject;

            _questText = HudUi.CreateText(bg.transform, "Text", 14, TextAnchor.MiddleLeft);
            _questText.supportRichText = true;
            HudUi.Stretch(_questText.rectTransform, 0f);
            _questText.rectTransform.offsetMin = new Vector2(10f, 0f);
            _questTracker.SetActive(false);
        }

        /// <summary>모험가 의뢰 + 받은 저주 계약 + 방 이벤트 효과를 줄마다 하나씩(없는 건 빼고). 전부 없으면 숨긴다.</summary>
        private void RefreshQuestTracker()
        {
            string text = null;
            var lines = 0;
            foreach (var line in new[] { RunQuest.TrackerText, Curses.TrackerText, RunBuffs.TrackerText })
            {
                if (line == null)
                    continue;
                text = text == null ? line : text + "\n" + line;
                lines++;
            }
            if (_questTracker.activeSelf != (text != null))
                _questTracker.SetActive(text != null);
            var rect = (RectTransform)_questTracker.transform;
            // 퍼즐 방에선 위 띠 아래에 퍼즐 진행 줄이 생기니 그 아래로 내린다(안 그러면 줄이 의뢰를 덮는다)
            var y = -(ActionBarLayout.TopBarHeight + 8f + PuzzleHud.ExtraTopInset);
            if (rect.anchoredPosition.y != y)
                rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, y);
            if (text == null || _questText.text == text)
                return;
            _questText.text = text;
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, 30f + 20f * (lines - 1));
        }

        private static readonly Color BandColor = new Color(0.04f, 0.04f, 0.05f, 1f);

        /// <summary>화면 맨 위 띠 한 줄 - 레벨·공격력 / 스테이지 진행 / 조작 안내 / [Tab] 스탯 버튼(BuildStatPanel).
        /// 카메라 영역이 이 띠 아래에서 시작해서 게임 화면을 가리지 않는다.</summary>
        private void BuildStatusPanel(Transform parent)
        {
            var band = HudUi.CreateImage(parent, "TopBar", BandColor);
            PixelUi.Slice(band, "Band");
            var rect = band.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(0f, -ActionBarLayout.TopBarHeight);
            rect.offsetMax = Vector2.zero;

            // 11-20 UI 개선: 위 띠 글자 키움(15·14·12 → 17·16·14), 조작 안내는 짧게 + 밝게(깨알 글씨라 안 읽혔음)
            _levelText = CreateBandText(band.transform, "Level", 17, 14f, 190f, TextAnchor.MiddleLeft);
            _levelText.fontStyle = FontStyle.Bold;
            _progressText = CreateBandText(band.transform, "Progress", 16, 210f, 460f, TextAnchor.MiddleLeft);

            // 조작 안내 - 대기 키(스페이스바)를 모르고 지나치지 않게. 오른쪽 [Tab] 스탯 버튼 바로 왼쪽.
            var controls = CreateBandText(band.transform, "Controls", 14, -500f - 130f, 500f, TextAnchor.MiddleRight);
            controls.text = Loc.T("이동 방향키·WASD   대기 Space   가방 I   메뉴 Esc");
            controls.color = new Color(0.78f, 0.8f, 0.86f);
            var controlsRect = controls.rectTransform;
            controlsRect.anchorMin = controlsRect.anchorMax = new Vector2(1f, 0.5f);
            controlsRect.pivot = new Vector2(0f, 0.5f);
        }

        /// <summary>위 띠 안 글자 - 왼쪽 끝 기준 x에서 width만큼.</summary>
        private static Text CreateBandText(Transform band, string name, int fontSize, float x, float width, TextAnchor alignment)
        {
            var text = HudUi.CreateText(band, name, fontSize, alignment);
            text.supportRichText = true;
            var rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(x, 0f);
            rect.sizeDelta = new Vector2(width, ActionBarLayout.TopBarHeight);
            return text;
        }

        private float _appliedViewportBottom = -1f;
        private float _appliedViewportHeight = -1f;

        private Camera _backdropCamera;

        /// <summary>화면 전체를 매 프레임 검게 지우는 배경 카메라(아무것도 안 그림, 메인 카메라보다 먼저). 메인 카메라가 HUD 띠·퍼즐 줄을 뺀
        /// 가운데만 그려서, 그 바깥의 HUD 그림이 없는 빈 곳은 아무도 안 지워 전에 그린 것이 남았다 - 화면 전체 번쩍임(성공·함정 폭발) 뒤
        /// 퍼즐 줄 양옆에 주황빛이 그대로 남던 문제(사용자 지적).</summary>
        private void EnsureBackdropCamera(Camera main)
        {
            if (_backdropCamera != null)
                return;
            var go = new GameObject("BackdropCamera");
            go.transform.SetParent(transform, false);
            _backdropCamera = go.AddComponent<Camera>();
            _backdropCamera.clearFlags = CameraClearFlags.SolidColor;
            _backdropCamera.backgroundColor = Color.black;
            _backdropCamera.cullingMask = 0; // 아무것도 안 그리고 지우기만
            _backdropCamera.depth = main.depth - 10f;
            _backdropCamera.rect = new Rect(0f, 0f, 1f, 1f);
            _backdropCamera.orthographic = true;
            _backdropCamera.useOcclusionCulling = false;
        }

        /// <summary>카메라가 위·아래 HUD 띠를 뺀 가운데만 그리게 한다. 캔버스 높이는 화면 비율마다 달라서(너비 기준
        /// 스케일) 매 프레임 비율을 다시 재고, 바뀐 때만 넣는다. 카메라 따라가기는 Camera.aspect·orthographicSize를 그때그때 읽어서 그대로 맞는다.</summary>
        private void ApplyCameraViewport()
        {
            var cam = Camera.main;
            var canvasHeight = _canvasRect.rect.height;
            if (cam == null || canvasHeight < 200f)
                return;
            EnsureBackdropCamera(cam);
            var bottom = ActionBarLayout.BottomAreaHeight / canvasHeight;
            // 퍼즐 안내 패널이 떠 있으면 그 아래부터 그린다(판이 패널에 가려지지 않게)
            var height = 1f - (ActionBarLayout.BottomAreaHeight + ActionBarLayout.TopBarHeight + PuzzleHud.ExtraTopInset) / canvasHeight;
            if (Mathf.Approximately(bottom, _appliedViewportBottom) && Mathf.Approximately(height, _appliedViewportHeight))
                return;
            _appliedViewportBottom = bottom;
            _appliedViewportHeight = height;
            cam.rect = new Rect(0f, bottom, 1f, height);
            // 영역이 줄어든 만큼 보이는 높이도 줄여 칸 크기를 HUD 넣기 전과 같게(방을 새로 불러올 때도 같은 계산).
            cam.orthographicSize = RoomController.CameraOrthoSize(cam);
        }

        /// <summary>Q/E 칸 - 쿨다운 덮개 비율의 분모는 "막 썼을 때의 남은 턴"(반지 효과로 줄어들 수 있어서 상수 대신 관찰값).</summary>
        private void RefreshSkillSlots()
        {
            // 특성 "되돌아오기" - 돌아올 수 있는 동안 Q 칸은 되돌아오기 그림 + 쓸 수 있는 칸(쿨다운 덮개 없음)
            var returning = _player.CanDashReturn;
            _dashSlot.SetIcon(returning && _dashReturnIcon != null ? _dashReturnIcon : _dashIcon);
            _dashSlot.Key.text = returning ? "R" : "Q";
            if (returning)
            {
                _dashSlot.SetCooldown(0, _dashCooldownMax);
                _dashSlot.Frame.color = _player.RootedTurns > 0 ? HudSlot.FrameNormal : HudSlot.FrameReady;
                _dashSlot.Label.color = Color.white;
            }
            else
                UpdateSkillSlot(_dashSlot, _player.DashCooldown, ref _dashCooldownMax, ref _lastDashCooldown,
                    _player.IsAimingDash, _player.RootedTurns > 0);
            UpdateSkillSlot(_spinSlot, _player.SpinCooldown, ref _spinCooldownMax, ref _lastSpinCooldown, false, false);
            if (_endlessSlots == null)
                return;
            for (var i = 0; i < _endlessSlots.Length; i++)
            {
                var slot = _endlessSlots[i];
                var skill = EndlessSkills.At(i);
                if (_endlessShown[i] != skill)
                {
                    _endlessShown[i] = skill;
                    slot.SetIcon(skill.HasValue ? EndlessSkills.Icon(skill.Value) : null);
                    _endlessCooldownMax[i] = skill.HasValue ? EndlessSkills.Cooldown(skill.Value, EndlessSkills.LevelAt(i)) : 1;
                }
                slot.Label.text = slot.Icon.enabled ? string.Empty : EndlessSkills.SlotLabel(i);
                UpdateSkillSlot(slot, skill.HasValue ? EndlessSkills.CooldownAt(i) : 0, ref _endlessCooldownMax[i], ref _lastEndlessCooldown[i], false, !skill.HasValue);
            }
        }

        private static void UpdateSkillSlot(HudSlot slot, int cooldown, ref int max, ref int last, bool active, bool blocked)
        {
            if (cooldown > last)
                max = cooldown;
            last = cooldown;
            slot.SetCooldown(cooldown, max);

            var ready = cooldown <= 0 && !blocked;
            slot.Frame.color = active ? HudSlot.FrameActive : ready ? HudSlot.FrameReady : HudSlot.FrameNormal;
            slot.Label.color = ready || active ? Color.white : HudSlot.TextDim;
        }

        private void BuildActionBar(Transform parent)
        {
            var bottom = new Vector2(0.5f, 0f);
            var slotSize = new Vector2(ActionBarLayout.SlotSize, ActionBarLayout.SlotSize);

            // 아래 띠 배경 - 카메라 영역이 이 위에서 시작한다(ApplyCameraViewport).
            var bandImage = HudUi.CreateImage(parent, "BottomBar", BandColor);
            PixelUi.Slice(bandImage, "Band");
            var band = bandImage.rectTransform;
            band.anchorMin = Vector2.zero;
            band.anchorMax = new Vector2(1f, 0f);
            band.pivot = new Vector2(0.5f, 0f);
            band.offsetMin = Vector2.zero;
            band.offsetMax = new Vector2(0f, ActionBarLayout.BottomAreaHeight);

            _dashSlot = new HudSlot(parent, "DashSlot", bottom,
                new Vector2(ActionBarLayout.SkillX(0), ActionBarLayout.SlotCenterY), slotSize, "Q");
            _dashIcon = PixelUi.Icon("Skill_Dash");
            _dashReturnIcon = PixelUi.Icon("Skill_DashReturn");
            _dashSlot.SetIcon(_dashIcon);
            _dashSlot.Label.text = _dashSlot.Icon.enabled ? string.Empty : Loc.T("대시");
            _spinSlot = new HudSlot(parent, "SpinSlot", bottom,
                new Vector2(ActionBarLayout.SkillX(1), ActionBarLayout.SlotCenterY), slotSize, "E");
            _spinSlot.SetIcon(PixelUi.Icon("Skill_Spin"));
            // 모바일 - 스킬 칸을 탭하면 Q/E(행동할 수 있을 때만)
            GameInput.RegisterTap(_dashSlot.Rect, Key.Q, () => _player != null && _player.CanAct && !_player.CanDashReturn);
            GameInput.RegisterTap(_dashSlot.Rect, Key.R, () => _player != null && _player.CanAct && _player.CanDashReturn); // 되돌아오기 중엔 R
            GameInput.RegisterTap(_spinSlot.Rect, Key.E, () => _player != null && _player.CanAct);
            _spinSlot.Label.text = _spinSlot.Icon.enabled ? string.Empty : Loc.T("회전\n베기");
            if (Endless.Active)
            {
                _endlessSlots = new HudSlot[EndlessSkills.SlotCount];
                for (var i = 0; i < EndlessSkills.SlotCount; i++)
                {
                    _endlessSlots[i] = new HudSlot(parent, "EndlessSkillSlot" + i, bottom,
                        new Vector2(ActionBarLayout.SkillX(2 + i), ActionBarLayout.SlotCenterY), slotSize, EndlessSkills.KeyLabel(i));
                    var key = EndlessSkills.KeyFor(i);
                    GameInput.RegisterTap(_endlessSlots[i].Rect, key, () => _player != null && _player.CanAct);
                }
            }

            _hpBar = new HudBar(parent, "HpBar", new Vector2(ActionBarLayout.HpBarCenterX, ActionBarLayout.HpBarBottom),
                new Vector2(ActionBarLayout.HpBarWidth, ActionBarLayout.HpBarHeight),
                new Color(0.78f, 0.2f, 0.22f), 15, new Color(0.92f, 0.95f, 1f, 0.95f)); // 보호막 = 흰색
            _hpBar.Label.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.9f);
            _expBar = new HudBar(parent, "ExpBar", Vector2.zero, Vector2.zero, new Color(0.85f, 0.7f, 0.25f), 12);
            _expBar.StretchAcrossBottom(ActionBarLayout.ExpBarHeight);
            _expBar.Label.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.9f);

            // 상태 안내 한 줄 - 체력 막대 바로 위, 가운데 정렬.
            _skillText = HudUi.CreateText(parent, "StatusLine", 15, TextAnchor.MiddleCenter);
            _skillText.supportRichText = true;
            var lineRect = _skillText.rectTransform;
            lineRect.anchorMin = bottom;
            lineRect.anchorMax = bottom;
            lineRect.pivot = new Vector2(0.5f, 0f);
            lineRect.anchoredPosition = new Vector2(0f, ActionBarLayout.StatusLineBottom);
            lineRect.sizeDelta = new Vector2(700f, 22f);
            var outline = _skillText.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.9f);

            BuildGoldBox(parent);
        }

        /// <summary>보유 골드(10-28 테스터 의견) - 아래 띠 오른쪽 끝(가방 칸 오른쪽 빈자리, 게임 화면 밖). 코인 그림 + 숫자.
        /// 터치 버튼(능력치 x -250)보다 오른쪽이라 모바일에서도 안 겹친다.</summary>
        private void BuildGoldBox(Transform parent)
        {
            _goldText = HudUi.CreateGoldBox(parent, new Vector2(1f, 0f), new Vector2(1f, 0.5f), new Vector2(-12f, ActionBarLayout.SlotCenterY));
            // 마석 칸(11-02 사용자 "던전에서도 골드 옆에 마석") - 골드 칸 왼쪽, 가방 칸(1280 기준 오른쪽 끝 ~1014)과 안 겹치게 폭 96
            _stoneText = HudUi.CreateCurrencyBox(parent, new Vector2(1f, 0f), new Vector2(1f, 0.5f), new Vector2(-12f - 150f - 6f, ActionBarLayout.SlotCenterY),
                "UI/Icons/ManaStone", new Color(0.79f, 0.63f, 1f), width: 96f);
        }

        private Text _stoneText;
        private int _shownStones = -1;

        private void BuildStatPanel(Transform parent)
        {
            // 위 띠 오른쪽 끝 토글 버튼
            var buttonGo = new GameObject("StatButton", typeof(RectTransform));
            buttonGo.transform.SetParent(parent, false);
            _statButtonRect = buttonGo.GetComponent<RectTransform>();
            _statButtonRect.anchorMin = new Vector2(1f, 1f);
            _statButtonRect.anchorMax = new Vector2(1f, 1f);
            _statButtonRect.pivot = new Vector2(1f, 1f);
            _statButtonRect.sizeDelta = new Vector2(110f, ActionBarLayout.TopBarHeight - 8f);
            _statButtonRect.anchoredPosition = new Vector2(-8f, -4f);
            var buttonImage = buttonGo.AddComponent<Image>();
            if (!PixelUi.Slice(buttonImage, "Button"))
                buttonImage.color = new Color(0.25f, 0.28f, 0.35f, 0.95f);

            var buttonText = CreateLabel(buttonGo.transform, Loc.T("[Tab] 스탯"), Vector2.zero, Vector2.zero);
            buttonText.rectTransform.anchorMin = Vector2.zero;
            buttonText.rectTransform.anchorMax = Vector2.one;
            buttonText.rectTransform.offsetMin = Vector2.zero;
            buttonText.rectTransform.offsetMax = Vector2.zero;
            buttonText.alignment = TextAnchor.MiddleCenter;

            // 버튼 아래 상태창, 그 바로 왼쪽에 유물 패널 - 높이는 RefreshStatPanels가 글에 맞춘다.
            const float statWidth = 340f;
            _statPanel = new ScrollTextPanel(parent, "StatPanel", statWidth, new Vector2(-16f, -StatPanelTop));
            _ownedRelicPanel = new ScrollTextPanel(parent, "OwnedRelicPanel", 300f, new Vector2(-16f - statWidth - 8f, -StatPanelTop));
        }

        /// <summary>글이 길면 마우스 휠이나 스크롤바 드래그로 넘겨 보는 글 패널. 이 프로젝트엔 EventSystem이
        /// 없어서(HandleUpgradeSelection 주석 참고) ScrollRect 대신 RectMask2D로 자르고, 휠·드래그는
        /// Pointer.current + 사각형 히트테스트로 직접 읽는다. 패널 높이는 글 길이에 맞추되 maxHeight에서 멈춘다.</summary>
        internal sealed class ScrollTextPanel // 로비 Tab 능력치 창(LobbyStatPanel)도 쓴다
        {
            private const float Padding = 18f; // 도트 패널 테두리(5px x4) 안쪽
            private const float BarWidth = 6f;
            private const float MinHandleHeight = 24f;
            private const float WheelStep = 48f;

            public readonly GameObject Root;
            private readonly RectTransform _rect;
            private readonly Text _text;
            private readonly GameObject _bar;
            private readonly RectTransform _barRect;
            private readonly RectTransform _handle;
            private string _shownText;
            private float _shownMaxHeight;
            private float _contentHeight;
            private float _offset;
            private bool _dragging;

            public ScrollTextPanel(Transform parent, string name, float width, Vector2 anchoredPosition)
            {
                Root = new GameObject(name, typeof(RectTransform));
                Root.transform.SetParent(parent, false);
                _rect = Root.GetComponent<RectTransform>();
                _rect.anchorMin = new Vector2(1f, 1f);
                _rect.anchorMax = new Vector2(1f, 1f);
                _rect.pivot = new Vector2(1f, 1f);
                _rect.sizeDelta = new Vector2(width, 100f);
                _rect.anchoredPosition = anchoredPosition;
                var rootImage = Root.AddComponent<Image>();
                if (!PixelUi.Slice(rootImage, "Panel"))
                    rootImage.color = PanelColor;

                // 글이 보이는 창 - 밖으로 나간 부분은 RectMask2D가 자른다. 오른쪽은 스크롤바 자리.
                var viewportGo = new GameObject("Viewport", typeof(RectTransform));
                viewportGo.transform.SetParent(Root.transform, false);
                var viewport = viewportGo.GetComponent<RectTransform>();
                viewport.anchorMin = Vector2.zero;
                viewport.anchorMax = Vector2.one;
                viewport.offsetMin = new Vector2(22f, Padding);
                viewport.offsetMax = new Vector2(-(BarWidth + 26f), -Padding);
                viewportGo.AddComponent<RectMask2D>();

                _text = CreateLabel(viewport, string.Empty, Vector2.zero, Vector2.zero);
                _text.supportRichText = true;
                _text.lineSpacing = 1.05f;
                _text.verticalOverflow = VerticalWrapMode.Overflow;

                var barGo = new GameObject("ScrollBar", typeof(RectTransform));
                barGo.transform.SetParent(Root.transform, false);
                _bar = barGo;
                _barRect = barGo.GetComponent<RectTransform>();
                _barRect.anchorMin = new Vector2(1f, 0f);
                _barRect.anchorMax = new Vector2(1f, 1f);
                _barRect.pivot = new Vector2(1f, 1f);
                _barRect.offsetMin = new Vector2(-20f - BarWidth, Padding);
                _barRect.offsetMax = new Vector2(-20f, -Padding);
                barGo.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.12f);

                var handleGo = new GameObject("Handle", typeof(RectTransform));
                handleGo.transform.SetParent(barGo.transform, false);
                _handle = handleGo.GetComponent<RectTransform>();
                _handle.anchorMin = new Vector2(0f, 1f);
                _handle.anchorMax = new Vector2(1f, 1f);
                _handle.pivot = new Vector2(0.5f, 1f);
                handleGo.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.55f);

                Root.SetActive(false);
            }

            private float ViewHeight => _rect.sizeDelta.y - Padding * 2f;
            private float MaxOffset => Mathf.Max(0f, _contentHeight - ViewHeight);

            /// <summary>매 프레임 불려도 되게 글이나 최대 높이가 바뀐 때만 다시 잰다.</summary>
            public void SetText(string text, float maxHeight)
            {
                if (text == _shownText && Mathf.Approximately(maxHeight, _shownMaxHeight))
                    return;
                _shownText = text;
                _shownMaxHeight = maxHeight;
                _text.text = text;
                _contentHeight = _text.preferredHeight;
                var height = Mathf.Min(maxHeight, _contentHeight + Padding * 2f);
                _rect.sizeDelta = new Vector2(_rect.sizeDelta.x, height);
                ApplyScroll();
            }

            public void ResetScroll()
            {
                _offset = 0f;
                _dragging = false;
                ApplyScroll();
            }

            public void HandleMouse(Pointer mouse)
            {
                if (mouse == null || MaxOffset <= 0f)
                {
                    _dragging = false;
                    return;
                }

                var pos = GameInput.PointerPosition;
                // 휠 값 크기는 Input System 버전/OS마다 달라서(±1 또는 ±120) 방향만 쓴다.
                var wheel = GameInput.ScrollY;
                if (wheel != 0f && RectTransformUtility.RectangleContainsScreenPoint(_rect, pos, null))
                {
                    _offset -= Mathf.Sign(wheel) * WheelStep;
                    ApplyScroll();
                }
                // 터치 - 글 위를 손가락으로 끌면 끈 만큼(화면 픽셀 → 캔버스 단위) 따라 움직인다.
                var drag = GameInput.TouchDragY;
                if (drag != 0f && !_dragging && RectTransformUtility.RectangleContainsScreenPoint(_rect, pos, null))
                {
                    _offset += drag / Mathf.Max(0.01f, _rect.lossyScale.y);
                    ApplyScroll();
                }

                if (GameInput.PointerDown && RectTransformUtility.RectangleContainsScreenPoint(_barRect, pos, null))
                    _dragging = true;
                if (!GameInput.PointerHeld)
                    _dragging = false;

                // 막대 위쪽(피벗)이 0, 아래로 갈수록 음수 - 손잡이 가운데가 마우스를 따라간다.
                if (_dragging && RectTransformUtility.ScreenPointToLocalPointInRectangle(_barRect, pos, null, out var local))
                {
                    var track = _barRect.rect.height - _handle.rect.height;
                    var t = track > 0f ? Mathf.Clamp01((-local.y - _handle.rect.height * 0.5f) / track) : 0f;
                    _offset = t * MaxOffset;
                    ApplyScroll();
                }
            }

            private void ApplyScroll()
            {
                var max = MaxOffset;
                _offset = Mathf.Clamp(_offset, 0f, max);
                _text.rectTransform.sizeDelta = new Vector2(0f, _contentHeight);
                _text.rectTransform.anchoredPosition = new Vector2(0f, _offset);

                var scrollable = max > 0.5f;
                if (_bar.activeSelf != scrollable)
                    _bar.SetActive(scrollable);
                if (!scrollable)
                    return;
                var view = ViewHeight;
                var handleHeight = Mathf.Max(MinHandleHeight, view * view / _contentHeight);
                _handle.sizeDelta = new Vector2(0f, handleHeight);
                _handle.anchoredPosition = new Vector2(0f, -(view - handleHeight) * (_offset / max));
            }
        }

        private void BuildTargetPanel(Transform parent)
        {
            _targetPanel = new GameObject("TargetPanel", typeof(RectTransform));
            _targetPanel.transform.SetParent(parent, false);
            var rect = _targetPanel.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(440f, 34f);
            rect.anchoredPosition = new Vector2(0f, -(ActionBarLayout.TopBarHeight + 8f)); // 위 띠 바로 아래
            _targetPanel.AddComponent<Image>().color = PanelColor;

            // 채움 막대 - 오른쪽 끝(anchorMax.x)을 체력 비율로 줄인다(Image.fillAmount는 스프라이트가
            // 있어야 동작해서, 스프라이트 없는 단색 Image로는 앵커 방식이 확실하다).
            var fillGo = new GameObject("Fill", typeof(RectTransform));
            fillGo.transform.SetParent(_targetPanel.transform, false);
            _targetFill = fillGo.GetComponent<RectTransform>();
            _targetFill.anchorMin = Vector2.zero;
            _targetFill.anchorMax = Vector2.one;
            _targetFill.offsetMin = new Vector2(3f, 3f);
            _targetFill.offsetMax = new Vector2(-3f, -3f);
            _targetFillImage = fillGo.AddComponent<Image>();

            var targetFrame = HudUi.CreateImage(_targetPanel.transform, "Frame", Color.white);
            if (PixelUi.Slice(targetFrame, "BarFrame", 2f))
                HudUi.Stretch(targetFrame.rectTransform, 0f);
            else
                Destroy(targetFrame.gameObject);

            _targetText = CreateLabel(_targetPanel.transform, string.Empty, Vector2.zero, Vector2.zero);
            _targetText.rectTransform.anchorMin = Vector2.zero;
            _targetText.rectTransform.anchorMax = Vector2.one;
            _targetText.rectTransform.offsetMin = Vector2.zero;
            _targetText.rectTransform.offsetMax = Vector2.zero;
            _targetText.alignment = TextAnchor.MiddleCenter;

            _targetPanel.SetActive(false);
        }

        /// <summary>화면 중앙을 덮는 반투명 패널 - 업그레이드 카드/승리 화면이 공유하는 뼈대.</summary>
        private GameObject BuildOverlayPanel(Transform parent, string name, Vector2 size, bool active)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.anchoredPosition = Vector2.zero;
            var image = go.AddComponent<Image>();
            if (!PixelUi.Slice(image, "Panel"))
                image.color = new Color(0f, 0f, 0f, 0.55f);
            go.SetActive(active);
            return go;
        }

        private void BuildBanner(Transform parent)
        {
            _bannerGo = new GameObject("Banner", typeof(RectTransform));
            _bannerGo.transform.SetParent(parent, false);
            var rect = _bannerRect = _bannerGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(560f, 44f);
            rect.anchoredPosition = new Vector2(0f, -(ActionBarLayout.TopBarHeight + 8f + 34f + 10f)); // 상단 타겟 체력바(높이 34) 아래
            var bannerImage = _bannerGo.AddComponent<Image>();
            bannerImage.color = PixelUi.Slice(bannerImage, "Panel") ? new Color(1f, 0.55f, 0.5f) : new Color(0.5f, 0.1f, 0.1f, 0.85f);

            _bannerText = CreateLabel(_bannerGo.transform, string.Empty, Vector2.zero, Vector2.zero);
            _bannerText.rectTransform.anchorMin = Vector2.zero;
            _bannerText.rectTransform.anchorMax = Vector2.one;
            _bannerText.rectTransform.offsetMin = Vector2.zero;
            _bannerText.rectTransform.offsetMax = Vector2.zero;
            _bannerText.alignment = TextAnchor.MiddleCenter;

            _bannerGo.SetActive(false);
        }

        private void BuildVictoryPanel(Transform parent)
        {
            _victoryPanel = BuildOverlayPanel(parent, "VictoryPanel", new Vector2(460f, 200f), active: false);

            _victoryText = CreateLabel(_victoryPanel.transform, string.Empty, new Vector2(10f, -170f), new Vector2(-10f, -10f));
            _victoryText.alignment = TextAnchor.MiddleCenter;
            _victoryText.fontSize = 20;
            _victoryText.fontStyle = FontStyle.Bold;
        }

        private void BuildDeathPanel(Transform parent)
        {
            _deathPanel = BuildOverlayPanel(parent, "DeathPanel", new Vector2(700f, 330f + DeathTipHeight), active: false);

            // 제목 = 사망 원인 대사(DeathCause, 열 때 채운다)
            _deathTitleText = CreateLabel(_deathPanel.transform, string.Empty, new Vector2(10f, -70f), new Vector2(-10f, -15f));
            _deathTitleText.alignment = TextAnchor.MiddleCenter;
            _deathTitleText.fontSize = 18;
            _deathTitleText.fontStyle = FontStyle.Bold;
            _deathTitleText.supportRichText = true;

            _deathPenaltyText = CreateLabel(_deathPanel.transform, string.Empty, new Vector2(10f, -105f), new Vector2(-10f, -72f));
            _deathPenaltyText.alignment = TextAnchor.MiddleCenter;
            _deathPenaltyText.fontSize = 15;
            _deathPenaltyText.color = new Color(1f, 0.6f, 0.4f);

            var prompt = CreateLabel(_deathPanel.transform, Loc.T("←/→ 또는 클릭: 시작 방 고르기"),
                new Vector2(10f, -216f), new Vector2(-10f, -194f));
            prompt.alignment = TextAnchor.MiddleCenter;
            prompt.fontSize = 13;
            prompt.color = new Color(0.7f, 0.72f, 0.78f);

            // 10-28 테스터: 계속하기만 누르다 로비(영약·장비)를 몰라 1층 보스에 18번 죽었다 - 로비 길을 글자 안내([L])가 아니라 버튼으로.
            // 누르면 그 키를 누른 것과 같다(GameInput.RegisterTap) - Enter = 고른 방에서 계속, L = 로비.
            _deathButtons.Clear();
            _deathButtons.Add(CreateDeathButton(Loc.T("계속하기  [Enter]"), -115f, new Color(0.22f, 0.3f, 0.42f), Key.Enter));
            _deathButtons.Add(CreateDeathButton(Loc.T("로비로 이동  [1]"), 115f, new Color(0.45f, 0.33f, 0.16f), Key.Digit1));

            // 맨 아래 - 노인의 조언 한 줄(LobbyGuide.DeathTip). 패널을 그만큼 늘렸다.
            _deathTipText = CreateLabel(_deathPanel.transform, string.Empty, new Vector2(30f, -315f - DeathTipHeight), new Vector2(-30f, -318f));
            _deathTipText.alignment = TextAnchor.MiddleCenter;
            _deathTipText.fontSize = 14;
            _deathTipText.supportRichText = true;
            _deathTipText.color = new Color(0.85f, 0.86f, 0.9f);
        }

        private const float DeathTipHeight = 56f;
        private readonly List<(RectTransform Rect, Image Image, Color Color)> _deathButtons = new List<(RectTransform, Image, Color)>();

        private (RectTransform, Image, Color) CreateDeathButton(string label, float x, Color color, Key key)
        {
            var image = HudUi.CreateImage(_deathPanel.transform, "DeathButton_" + key, color);
            PixelUi.Slice(image, "Button");
            var rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(210f, 38f);
            rect.anchoredPosition = new Vector2(x, -240f); // 방 지도(문 아래 끝 약 -181)·안내 줄 아래, 노인의 조언 줄(-318~) 위
            var text = HudUi.CreateText(rect, "Label", 16, TextAnchor.MiddleCenter);
            text.text = label;
            text.fontStyle = FontStyle.Bold;
            HudUi.Stretch(text.rectTransform, 0f);
            GameInput.RegisterTap(rect, key, () => IsDeathChoiceOpen);
            return (rect, image, color);
        }
        private Text _deathTipText;

        private void BuildRoomSelectPanel(Transform parent)
        {
            _roomSelectPanel = BuildOverlayPanel(parent, "RoomSelectPanel", new Vector2(700f, 280f), active: false);

            _roomSelectTitle = CreateLabel(_roomSelectPanel.transform, string.Empty, new Vector2(10f, -55f), new Vector2(-10f, -15f));
            _roomSelectTitle.alignment = TextAnchor.MiddleCenter;
            _roomSelectTitle.fontSize = 20;
            _roomSelectTitle.fontStyle = FontStyle.Bold;

            var prompt = CreateLabel(_roomSelectPanel.transform, Loc.T("←/→ 또는 클릭: 고르기   B: 보스방   [Enter/Space] 시작  (깬 뒤엔 다음 방으로)"),
                new Vector2(10f, -265f), new Vector2(-10f, -225f));
            prompt.alignment = TextAnchor.MiddleCenter;
            prompt.fontSize = 15;
        }

        /// <summary>anchorMin/Max를 (0,1)/(1,1)로 고정하고 offsetMin/Max로 위치를 잡는 상단-정렬
        /// 텍스트 라벨 헬퍼 - 이 HUD의 모든 텍스트가 같은 규칙을 쓴다.</summary>
        private static Text CreateLabel(Transform parent, string content, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;

            var text = go.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.alignment = TextAnchor.UpperLeft;
            text.fontSize = 15;
            text.color = Color.white;
            text.text = content;
            return text;
        }
    }
}

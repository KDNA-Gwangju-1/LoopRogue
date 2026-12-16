#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;
using UnityEngine.SceneManagement;

namespace LoopRogue
{
    /// <summary>에디터 전용 자동 플레이 봇 - 메뉴 "LoopRogue/자동 플레이 봇으로 시작"으로 켠다. 한 번 실행에
    /// RunsPerSession판을 연속으로 돈다: 매 판 저장 데이터를 초기화한 뒤 타이틀 → 로비(쇼핑) → Main(이동/전투/
    /// 레벨업 카드) → 사망/보스 클리어 → 로비를 반복. 한 판은 스테이지 10 보스 격파, 한 스테이지에서
    /// MaxDeathsPerStage번 사망(=벽), 한 시도가 MaxTurnsPerAttempt턴 초과(=끼임) 중 하나로 끝난다. 전부 끝나면
    /// 판별 결과 + 평균을 프로젝트 폴더 BotLogs/에 쓰고 Play를 멈춘다. 게임 코드와는 공개 API(PlayerActor.BotAct,
    /// GameHUD.ChooseUpgrade 등)로만 통신한다.</summary>
    public class AutoPlayBot : MonoBehaviour
    {
        public const string EnabledPrefKey = "LoopRogue_AutoPlayBot_Enabled";

        private const int RunsPerSession = 100;

        /// <summary>"층별 순수 난이도 측정" 모드(EditorPrefs ModePrefKey = StageTestMode) - 일반 모드가 남긴 기준 상태
        /// (BotLogs/reference_snapshots.tsv, 층마다 "그 층에 들어갈 때 전체 저장 상태"의 중앙값 판)를 불러와서 각 층만
        /// TrialsPerStage번씩 반복한다. 모든 시도가 같은 상태로 시작하니 이전 층 파밍량과 무관한 그 층 자체의 난이도가 나온다.</summary>
        public const string ModePrefKey = "LoopRogue_AutoPlayBot_Mode";

        // ---- 특성 빌드(11-02 사용자 "봇이 특성을 찍게, 대시/회전 × 골드(상인)/탐색" + "한 갈래를 마스터하고 다음 갈래") - 로비마다 남은 포인트로
        // 첫 갈래 1→5칸을 다 찍고 두 번째 갈래 1→5칸(다음 칸 비용이 모자라면 거기서 멈추고 다음 로비에). 전투 먼저 / 생활 먼저 두 순서.
        // "" = 특성 안 찍음(예전 봇 그대로). ----
        public const string TraitBuildPrefKey = "LoopRogue_AutoPlayBot_TraitBuild";
        public static readonly (string Key, string Name, int First, int Second)[] TraitBuilds =
        {
            ("dash_trade", "대시 → 상인", 0, 3),
            ("trade_dash", "상인 → 대시", 3, 0),
            ("dash_explore", "대시 → 탐색", 0, 2),
            ("explore_dash", "탐색 → 대시", 2, 0),
            ("spin_trade", "회전 → 상인", 1, 3),
            ("trade_spin", "상인 → 회전", 3, 1),
            ("spin_explore", "회전 → 탐색", 1, 2),
            ("explore_spin", "탐색 → 회전", 2, 1),
        };
        private int _traitBuild = -1;
        public const string StageTestMode = "stage_test";

        /// <summary>"보스 배율 찾기" 모드 - 층마다 그 층 입장 상태(실제 플레이어가 들어오는 상태, 일반 모드가 남긴 기준 파일)로
        /// 시작해서 보스 세기를 SweepScales만큼 바꿔가며 재고, 목표 사망 수(TargetDeaths)에 맞는 배율을 보간해서 새
        /// BossPatternBalance 값을 제안한다. 값을 바꾸면 다음 층들 입장 상태도 바뀌므로 "배율 찾기 → 일반 모드"를 몇 번 반복한다.
        /// (처음엔 한 층 앞 입장 상태로 쟀는데, 실제 게임은 앞 층에서 파밍한 상태로 들어와서 곡선이 목표와 크게 어긋났다.)</summary>
        public const string BossSweepMode = "boss_sweep";
        private static readonly float[] SweepScales = { 0.7f, 0.85f, 1f, 1.2f, 1.45f };
        private const int SweepTrials = 20;

        /// <summary>목표 층별 평균 사망(실제 게임 곡선 = 그 층 입장 상태로 시작) - 사용자가 고른 리듬
        /// "5층·10층이 벽": 2~4층 완만 → 5층 중간 보스 → 6층 숨 돌리기 → 다시 오르다 10층 최종 보스.</summary>
        private static readonly Dictionary<int, float> TargetDeaths = new Dictionary<int, float>
        {
            { 2, 3 }, { 3, 4 }, { 4, 5 }, { 5, 15 }, { 6, 5 }, { 7, 8 }, { 8, 10 }, { 9, 12 }, { 10, 20 },
        };

        /// <summary>GameBootstrap.BossPatternBalance의 현재 값(제안값 계산용 - 바꾸면 여기도 같이).</summary>
        private static readonly Dictionary<int, float> CurrentBossBalance = new Dictionary<int, float>
        {
            { 1, 1.42f }, { 2, 2.46f }, { 3, 1.28f }, { 4, 2.43f }, { 5, 4.13f }, { 6, 2.59f }, { 7, 2.86f }, { 8, 3.48f }, { 9, 3.77f }, { 10, 4.70f },
        };

        /// <summary>"N층 보스방 앞까지" 모드 - 새 저장으로 한 판을 평소처럼(성장·장비 포함) 빠르게 돌다가 목표 층의 마지막 일반 방(방10)을
        /// 클리어하면 그 자리에서 멈추고 화면·연출을 다시 켜서 사람에게 넘긴다(출구로 걸어가면 보스방). 목표 전에 막히면(사망 한도·끼임·시간)
        /// 그 자리에서 넘긴다.</summary>
        public const string HandoffMode = "handoff";
        public const string HandoffStagePrefKey = "LoopRogue_AutoPlayBot_HandoffStage";
        private bool _handoff;
        private int _handoffStage;
        private bool _clearedCurrentRoom; // 지금 방을 이번 시도에 클리어했는지(인계 판단용 - 사망 후 같은 방 이름으로 다시 깔려도 초기화)
        private int _savedVSync;
        private int _savedTargetFrameRate;
        private bool _savedRunInBackground;
        private static readonly List<Behaviour> DisabledByBot = new List<Behaviour>();

        private bool _sweep;
        private const int TrialsPerStage = 30;

        /// <summary>"N층 보스방 반복" 모드(10-26 사용자) - 기준 상태(그 층을 막 깬 판 = N+1층 입장 상태, 없으면 N층 입장 상태)로 N층 보스방에서
        /// 바로 시작해 목숨 하나로 싸운다. 죽으면 실패, 보스를 잡으면 성공으로 그 회차를 끝내고 BossTrialRuns번 반복해 몇 번 깨는지 잰다.</summary>
        public const string BossTrialMode = "boss_trial";
        public const string BossTrialStagePrefKey = "LoopRogue_AutoPlayBot_BossTrialStage";
        private const int BossTrialRuns = 50;
        private bool _bossTrial;
        private int _bossTrialStage;
        private const string ReferenceFileName = "reference_snapshots.tsv";

        /// <summary>"유물 테스트" 모드(10-27 사용자) - 유물 36개를 하나씩(맨 앞은 유물 없음 = 비교 기준) 그것 하나만 가진 채 RelicTestStage층 기준 상태로
        /// RelicTrials번씩 돈다. 유물마다 실제 발동 횟수(Relics.Triggered), 에러(예외) 수, 클리어·사망·턴을 표로 남긴다 - "발동 0"이면 버그거나 상황이 안 나온 것.
        /// 상황을 만들려고: 방 이벤트는 보물상자 + 도전의 깃발·미믹(LoopManager.ForceTestEvents), 방을 비우면 상인·그림자 거래상이 번갈아(RoomController.ForceNpcForTest),
        /// 아이템은 가질 수 있는 만큼 채우고, 누적 사망 20·이 층 사망 3으로 시작(멈춘 회중시계·되풀이의 각인).</summary>
        public const string RelicTestMode = "relic_test";
        private const int RelicTestStage = 6;
        private const int RelicTrials = 5; // 3회는 사망·턴 차이가 운에 너무 흔들렸다(10-27 첫 실행)
        private bool _relicTest;
        private readonly List<RelicType?> _relicCases = new List<RelicType?>();
        private int[] _relicMarkStart;
        private int _errorCount;
        private readonly Dictionary<string, string> _firstErrorByCase = new Dictionary<string, string>();

        private bool _stageTest;
        private int TrialsPerCase => _relicTest ? RelicTrials : _bossTrial ? BossTrialRuns : _sweep ? SweepTrials : TrialsPerStage;
        private int SessionRuns => _stageTest ? _testCases.Count * TrialsPerCase : _handoff ? 1 : RunsPerSession;

        /// <summary>각 층을 "몇 층 입장 상태로" 시험할지 - 0 = 그 층 입장 상태, -1 = 한 층 앞 입장 상태.
        /// 그 층 입장 상태에는 바로 앞 층에서 죽으며 파밍한 성장이 이미 들어있어서, 앞 층 상태로도 같이 재야
        /// "앞 층 파밍 덕에 쉬운 건지, 원래 쉬운 층인지"를 구분할 수 있다.</summary>
        private static readonly int[] TestPowerOffsets = { -1, 0 };

        // 기준 상태: 층 -> (키 -> 값(int 또는 float))
        private readonly Dictionary<int, Dictionary<string, object>> _reference = new Dictionary<int, Dictionary<string, object>>();
        private readonly List<(int Stage, int Power, float Scale)> _testCases = new List<(int, int, float)>();

        // 일반 모드에서 모은 "층 입장 시 저장 상태"(판, 층, 상태)
        private readonly List<(int Run, int Stage, Dictionary<string, object> Prefs)> _entrySnapshots =
            new List<(int, int, Dictionary<string, object>)>();
        /// <summary>한 프레임에 턴을 몇 개 돌릴지를 개수 대신 시간으로 정한다 - 프레임 자체(에디터 화면 갱신 등)에 드는
        /// 고정 비용을 최대한 많은 턴에 나눠 쓰려는 것. 너무 키우면 에디터가 멈춘 것처럼 보이니 50ms 정도로 둔다.
        /// (10-19에 200ms로 키워 봤더니 프레임 수는 줄었지만 프레임당 바깥 비용이 13 → 38ms로 늘어 300판이 오히려 10% 느렸다.)</summary>
        private const double FrameBudgetMs = 50.0;

        /// <summary>사망 시 로비 씬을 실제로 다녀오지 않고 제자리에서 쇼핑 후 방1부터 다시(LobbyTripInPlace).
        /// 로비/씬 전환 자체를 검증하고 싶을 땐 false로.</summary>
        private const bool FastDeathLobby = true;
        private const int MaxDeathsPerStage = 60;    // 이보다 많이 죽으면 "벽"으로 보고 그 판 종료(40이었는데 10층 목표가 평균 약 31회라 운 나쁜 판이 걸려서 사용자 결정으로 60)
        private const float MaxRealSeconds = 43200f; // 전체 실행 제한(12시간 - 10-23에 1000판으로 늘리며 3시간에서)

        /// <summary>판 수가 많으면 방/레벨업/로비 같은 상세 로그는 끄고 판 결과와 요약만 남긴다(100판이면 파일이 수십 MB).</summary>
        private static readonly bool DetailedLog = RunsPerSession <= 10; // 층 테스트 모드는 항상 요약만
        private const int MaxTurnsPerAttempt = 3000; // 한 번 시도가 이보다 길면 끼인 걸로 보고 그 판 종료(방을 키우면서 1500 -> 3000)
        private const int EventGiveUpTurns = 20;     // 방에 들어와서 이 턴 안에 이벤트 칸을 못 밟으면 그 방에선 포기

        private static readonly Vector2Int[] Directions =
            { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        /// <summary>사망 시 로그에 남길 "죽기 직전" 맵 개수(+ 죽은 순간 1장).</summary>
        private const int MapFramesBeforeDeath = 3;

        /// <summary>방 입장 시 시작 배치 맵도 남길지(상세 로그 모드일 때만).</summary>
        private const bool LogMapOnRoomStart = true;

        private readonly Queue<MapFrame> _recentMaps = new Queue<MapFrame>(); // 글자로는 사망 때만 그린다(매 턴 문자열 만들던 게 봇 시간을 많이 먹었다)
        private readonly Queue<string> _recentDecisions = new Queue<string>(); // 끼임 진단용 - 최근 봇 판단 이유
        private string _lastDecision;

        /// <summary>레벨업 카드 우선순위(앞일수록 선호) - "적당히 괜찮게 고르는 플레이어" 흉내.
        /// 체력이 40% 미만이면 완전 회복을 최우선으로 고른다.</summary>
        private static readonly string[] CardPriority =
        {
            "공격력 강화", "흡혈", "체력 강화", "투지", "광폭화", "혈투", "날카로움", "급소 노리기", "처치 회복", "힘", "단단함", "균형 잡힌 몸", "근성", "체력",
            "몸놀림", "균형 성장", "수호막", "학습", "모험심", "반짝 집중", "수집", "방어", "철갑", "짧은 수련", "황금 욕심", "행운의 동전", "숨 고르기", "완전 회복",
        };

        /// <summary>한 판의 결과 - 스테이지 배열은 인덱스 0 = 스테이지 1, 클리어 못 한 스테이지는 -1.</summary>
        private class RunResult
        {
            public int Index;
            public int TestStage;            // 층 테스트 모드에서 이 시도가 측정한 층
            public RelicType? TestRelic;     // 유물 테스트 모드 - 이 시도가 가진 유물(null = 유물 없음, 비교 기준)
            public int RelicTriggers;        // 유물 테스트 모드 - 그 유물이 발동한 횟수
            public int Errors, ErrorsAtStart; // 유물 테스트 모드 - 이 시도 동안 난 에러(예외) 수
            public int TestPower;            // 층 테스트 모드 - 몇 층 입장 상태로 시작했는지
            public float TestScale = 1f;     // 보스 배율 찾기 모드 - 보스 세기에 곱한 값
            public float BossHpAtDeath = -1f; // 보스방 반복 모드 - 죽을 때 보스 남은 체력 비율(못 죽었으면 -1)
            public int BossTurns;            // 보스방 반복 모드 - 보스방에서 보낸 턴
            public int TestBossDeaths;       // 층 테스트 모드 - 그중 보스방 사망
            public string EndReason;
            public bool Completed;
            public int ReachedStage;
            public int TotalTurns;
            public int TotalDeaths;
            public int GoldEarned;
            public int FinalLevel;
            public float Seconds;
            public readonly int[] StageDeaths = Enumerable.Repeat(-1, StageProgress.MaxStage).ToArray();
            public readonly int[] StageTurns = Enumerable.Repeat(-1, StageProgress.MaxStage).ToArray();
            public readonly int[] StageClearLevel = Enumerable.Repeat(-1, StageProgress.MaxStage).ToArray();

            // 구매/성장 통계
            public readonly int[] SinglePulls = new int[3];  // ItemSlot 순서, 1회 뽑기 횟수
            public readonly int[] MultiPulls = new int[3];   // 10연차 횟수
            public readonly int[] TotalPulls = new int[3];   // 실제 뽑은 장비 수(1회 + 10연차×10)
            public readonly int[] ShopLevels = new int[3];
            public readonly int[] Potions = new int[3];      // 공격력/체력/치명타
            public int GoldSpentGacha;
            public int GoldSpentPotion;
            public int GoldLostDeath;
            public int LevelUps;
            public int EternalCount;
            public float FinalAttack;
            public float FinalMaxHealth;
            public float FinalCritChance;
            public float FinalCritMultiplier;

            // 방 랜덤화/보스 패턴/이벤트 통계
            public int PatternResolves;   // 보스 예고 공격 발동 횟수
            public int Enrages;           // 보스 광폭화 횟수
            public int Heals, Charges, ChargeHits, Blinks, Splits; // 새 몹: 치유사 회복, 돌진(적중), 도적 순간이동, 분열체 갈라짐
            public int Knights, KnightKills, KnightReads, KnightSlashes, KnightSlashHits, RelicReads; // 히든 몹 기억하는 기사: 등장, 처치, 간파, 강타(적중), 유물 "기사의 기억"으로 피함
            public int KnightEchoes, KnightEchoHits; // 기억 재현(적중)
            public int OgreFalls, PlayerCracks; // 2층 오우거 균열 - 오우거가 빠진 횟수 / 봇이 빠진 횟수
            public int GolemCrystalBreaks, GolemBlastKills, GolemRubbleBreaks; // 3층 수정 깸 / 수정 폭발 즉사 / 폭발에 깨진 바위
            public int BoarCrashes;     // 1층 멧돼지가 기둥에 박은 횟수
            public int BoarDeadlineKills; // 1층 기둥 제한 턴 즉사
            public int OgreHoleFills, OgreCollapseKills; // 2층 구멍 메움 / 붕괴 즉사
            public int DoomTransfers, DoomOrbHits; // 9층 죽음의 낙인을 리치에게 옮긴 횟수 / 쫓아오는 구체에 맞은 횟수
            public int[] GimmickKills = new int[11];      // 4~10층 기믹 즉사(인덱스 = 층)
            public int[] MirrorPhaseKills = new int[5];   // 10층 기믹 단계별 즉사(1 거울상 / 2 내 거울상 / 3 빛 / 4 발악)
            public int SmithsMet;    // 히든 NPC 대장장이를 만난 횟수
            public bool SmithForged; // Unknown 세트를 받았는지
            public int SmithForgeStage; // 받은 층
            public int Puzzles;           // 퍼즐·미니게임 방(봇은 성공으로 치고 넘어감 - 카드 1장씩)
            public int PatternHits;       // 그중 맞은 횟수
            public int Dodges;            // 봇이 예고 칸에서 피한 횟수
            public int CrossfireDetours;  // 궁수 십자포화를 피하려고 최단 경로와 다른 칸으로 간 횟수
            public int Waits;             // 봇이 대기한 횟수
            public int Spins;             // 회전 베기 사용
            public int DashStrikes;       // 대시로 몹에게 붙어 때린 횟수
            public int DashDodges;        // 한 칸 이동으로는 예고 칸을 못 벗어나 대시로 피한 횟수
            public int RootedTurns;       // 거미줄에 묶여 보낸 턴
            public int[] ItemObtained = new int[ItemInfo.Count];
            public int[] ItemUsed = new int[ItemInfo.Count];
            public int ShieldFlanks;      // 방패 정면을 피해 옆으로 돌아간 이동
            public int ShieldBlocks;      // 방패 정면을 때려 피해가 줄어든 횟수
            public int BombExplosions;    // 폭발병 폭발
            public int BombHits;          // 그중 플레이어가 맞은 횟수
            public readonly int[] Kills = new int[KillNames.Length]; // 몹 종류별 처치(KillNames 순서)
            public readonly int[] Events = new int[RoomEventActor.TypeCount]; // RoomEventType 순서

            // NPC 통계
            public int MerchantsMet;       // 떠돌이 상인 등장
            public int WanderersMet;       // 길 잃은 모험가 등장
            public int CurseNpcsMet;       // 그림자 거래상 등장
            public int RelicDealersMet;    // 떠돌이 마석 상인 등장(10-29)
            public int RelicDraws;         // 마석 상인에게 뽑은 유물 수
            public int CursesTaken;        // 저주 계약 횟수
            public int NpcTalks;           // 실제로 말을 건 횟수(못 가서 포기한 건 빠짐)
            public readonly int[] MerchantBuys = new int[4]; // NpcActor.StockKind 순서
            public int GoldSpentMerchant;
            public int QuestAccepted;      // 모험가 의뢰 받은 횟수
            public int QuestCompleted;     // 방 10에서 보고해 보상 받은 횟수
            public int SlotTicketSpins;    // 로비에서 슬롯 이용권으로 돌린 횟수
            public int SlotTicketPayout;   // 그 당첨금 합
            public int LobbyQuestGold;     // 시간지기 노인에게 받은 보상 합
        }

        private static readonly string[] StockKindNames = { "영약", "뽑기권", "슬롯이용권", "아이템" };

        /// <summary>처치 통계 분류 - 0~8은 EnemyKind 순서, 분열 조각/정예/미믹/졸개/보스는 따로 센다(한 마리는 한 칸에만).
        /// 폭발병이 스스로 터진 건 처치가 아니라 여기 안 들어간다(폭발 횟수는 따로 기록).</summary>
        private static readonly string[] KillNames = { "근접", "궁수", "방패병", "거미", "폭발병", "치유사", "돌진병", "분열체", "도적", "분열 조각", "정예", "미믹", "졸개", "보스", "반격병", "주문술사" };
        private static readonly string[] KillKeys = { "melee", "ranged", "shield", "spider", "bomber", "healer", "charger", "splitter", "assassin", "split_child", "elite", "mimic", "minion", "boss" };

        private static int KillIndex(EnemyActor e) =>
            e.IsBoss ? 13 : e.IsMinion ? 12 : e.IsMimic ? 11 : e.IsElite ? 10 : e.IsSplitChild ? 9
            : e.Kind == EnemyKind.Sentinel ? 14 : e.Kind == EnemyKind.Caster ? 15 : (int)e.Kind;

        /// <summary>맵 기록 글자 - B 보스, m 졸개, A 궁수, S 방패병, W 거미, O 폭발병, H 치유사, C 돌진병, J 분열체(j 조각), R 도적, N 반격병, Q 주문술사, M 근접.</summary>
        private static char EnemyChar(EnemyActor e) =>
            e.IsBoss ? 'B' : e.IsMinion ? 'm' : e.IsSplitChild ? 'j' : e.Kind switch
            {
                EnemyKind.Ranged => 'A',
                EnemyKind.Shield => 'S',
                EnemyKind.Spider => 'W',
                EnemyKind.Bomber => 'O',
                EnemyKind.Healer => 'H',
                EnemyKind.Charger => 'C',
                EnemyKind.Splitter => 'J',
                EnemyKind.Assassin => 'R',
                EnemyKind.Sentinel => 'N',
                EnemyKind.Caster => 'Q',
                _ => 'M',
            };

        private void OnEnemyKilled(EnemyActor enemy)
        {
            if (_run != null && enemy != null)
                _run.Kills[KillIndex(enemy)]++;
        }

        private Dictionary<string, int> KillDict(int[] kills)
        {
            var d = new Dictionary<string, int>();
            for (var i = 0; i < KillKeys.Length; i++)
                d[KillKeys[i]] = kills[i];
            d["total"] = kills.Sum();
            return d;
        }

        private static readonly string[] EventNames = Enumerable.Range(0, RoomEventActor.TypeCount).Select(i => RoomEventActor.Name((RoomEventType)i)).ToArray();

        private static readonly PotionType[] PotionOrder = { PotionType.Attack, PotionType.Health, PotionType.Critical };
        private static readonly string[] SlotNames = { "검", "갑옷", "반지" };

        private StreamWriter _log;
        private float _sessionStartTime;
        private float _runStartTime;
        private string _lastScene;
        private bool _sceneHandled;
        private bool _sessionFinished;
        private bool _runEnding; // 판이 끝나서 다음 판으로 넘어가는 중(이번 프레임엔 더 아무것도 안 함)

        // Main 씬 참조(씬이 바뀔 때마다 다시 찾음)
        private PlayerActor _player;
        private RoomController _room;
        private GameHUD _hud;
        private string _lastRoomName;

        // 현재 판 통계
        private RunResult _run;
        private int _attemptTurns;
        private int _roomTurns;
        private readonly List<float> _hpHistory = new List<float>(); // 최근 몇 턴 체력(사망 직전 체력 기록용)
        private int _turnsSinceProgress; // 적 체력 합이 마지막으로 줄어든 뒤 지난 턴(십자포화 회피 포기 판단용)
        private float _lastEnemyHealthSum;
        private int _stageDeaths;
        private int _stageTurns;
        private int _enteredStage;
        private int _lastGold;
        private int _lastKnownLevel = 1;
        private int _lastEventCount;
        private int _lastShieldBlocks;
        private int _lastRoomClearCount;
        private double _roomDamageStart;
        private readonly Dictionary<int, List<float>> _firstTryRoomDamage = new Dictionary<int, List<float>>();
        private readonly Dictionary<int, List<float>> _firstTryEndHp = new Dictionary<int, List<float>>();
        private readonly Dictionary<int, int> _roomDeathsByStage = new Dictionary<int, int>();
        private readonly Dictionary<int, HashSet<int>> _runsReachedStage = new Dictionary<int, HashSet<int>>();
        private int _lastBombExplosions, _lastBombHits;

        // 속도 측정(요약에 표시)
        private readonly Stopwatch _frameWatch = new Stopwatch();
        private double _simMs;
        private int _simFrames;
        private int _sceneLoads;

        // 전체 통계
        private readonly List<RunResult> _results = new List<RunResult>();
        private readonly Dictionary<string, int> _cardPicks = new Dictionary<string, int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!UnityEditor.EditorPrefs.GetBool(EnabledPrefKey, false))
                return;

            var go = new GameObject("AutoPlayBot");
            DontDestroyOnLoad(go);
            go.AddComponent<AutoPlayBot>();
        }

        private void Start()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            PlayerActor.EnemyKilled += OnEnemyKilled;
            LoopManager.SkipLobbyAfterStageClear = true;
            RoomController.EnemyTurnWatch.Reset();
            RoomController.LoadRoomWatch.Reset();
            var dir = Path.Combine(Application.dataPath, "..", "BotLogs");
            Directory.CreateDirectory(dir);
            var path = Path.GetFullPath(Path.Combine(dir, $"bot_{DateTime.Now:yyyyMMdd_HHmmss}.txt"));
            var mode = UnityEditor.EditorPrefs.GetString(ModePrefKey, "");
            var buildKey = UnityEditor.EditorPrefs.GetString(TraitBuildPrefKey, "");
            _traitBuild = Array.FindIndex(TraitBuilds, b => b.Key == buildKey);
            UnityEditor.EditorPrefs.SetString(TraitBuildPrefKey, ""); // 한 번만 - 다음에 다른 봇 메뉴(층 측정 등)를 켜도 특성이 따라가지 않게
            if (_traitBuild >= 0)
                path = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + "_" + buildKey + ".txt");
            _sweep = mode == BossSweepMode;
            _bossTrial = mode == BossTrialMode;
            _relicTest = mode == RelicTestMode;
            LoopManager.ForceTestEvents = _relicTest;
            RoomController.ForceNpcForTest = _relicTest;
            if (_relicTest)
                Application.logMessageReceived += OnLogMessage;
            _bossTrialStage = Mathf.Clamp(UnityEditor.EditorPrefs.GetInt(BossTrialStagePrefKey, 1), 1, StageProgress.MaxStage);
            _stageTest = mode == StageTestMode || _sweep || _bossTrial || _relicTest;
            LoopManager.BotStartAtBoss = _bossTrial;
            _handoff = mode == HandoffMode;
            _handoffStage = Mathf.Clamp(UnityEditor.EditorPrefs.GetInt(HandoffStagePrefKey, 1), 1, StageProgress.MaxStage);
            if (_handoff)
                path = Path.Combine(Path.GetDirectoryName(path), "handoff_" + Path.GetFileName(path).Substring(4));
            if (_stageTest)
            {
                path = Path.Combine(Path.GetDirectoryName(path), (_relicTest ? "relictest_" : _sweep ? "bosssweep_" : "stagetest_") + Path.GetFileName(path).Substring(4));
                if (!LoadReference(Path.Combine(dir, ReferenceFileName)))
                {
                    Debug.LogError($"[AutoPlayBot] 기준 상태 파일({ReferenceFileName})이 없습니다 - 일반 모드 봇을 먼저 한 번 돌리세요.");
                    _sessionFinished = true;
                    UnityEditor.EditorPrefs.SetBool(EnabledPrefKey, false);
                    UnityEditor.EditorPrefs.SetString(ModePrefKey, "");
                    UnityEditor.EditorApplication.isPlaying = false;
                    return;
                }
            }
            _log = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
            _events = new StreamWriter(Path.ChangeExtension(path, null) + "_events.jsonl", false, new UTF8Encoding(false));
            Debug.Log($"[AutoPlayBot] 시작 ({(_stageTest ? "층별 순수 난이도 측정, " : "")}{SessionRuns}판) - 로그: {path}");

            DamagePopup.Suppressed = true;
            Loc.ForceKorean = true; // 봇 판단(카드 이름 비교)·로그는 한국어 기준
            GameHUD.AutoPlayActive = true; // 시작 방 고르기 창을 안 띄움(봇은 항상 방1부터)
            _savedVSync = QualitySettings.vSyncCount;
            _savedTargetFrameRate = Application.targetFrameRate;
            _savedRunInBackground = Application.runInBackground;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            Application.runInBackground = true; // 에디터 창이 포커스를 잃어도 느려지지 않게

            _sessionStartTime = Time.realtimeSinceStartup;
            Log(_stageTest
                ? _relicTest ? $"=== 유물 테스트: 유물 없음 + {_relicCases.Count - 1}개 × {TrialsPerCase}회 ({_testCases[0].Stage}층, {_testCases[0].Power}층 입장 기준 상태, 그 층 보스를 잡으면 끝) ==="
                : _bossTrial ? $"=== {_bossTrialStage}층 보스방 반복: {TrialsPerCase}회 ({_testCases[0].Power}층 입장 기준 상태로 보스방에서 시작, 목숨 하나) ==="
                : $"=== {(_sweep ? "보스 배율 찾기" : "층별 순수 난이도 측정")}: {_testCases.Count}조합 × {TrialsPerCase}회 (기준 상태에서 시작, 그 층 보스를 잡으면 종료) ==="
                : _handoff ? $"=== {_handoffStage}층 보스방 앞까지 자동 진행 후 인계 ==="
                : $"=== 자동 플레이 {RunsPerSession}판 연속 시작 ===" + (_traitBuild >= 0 ? $" (특성 빌드: {TraitBuilds[_traitBuild].Name})" : ""));
            BeginRun();
        }

        private void OnDestroy()
        {
            DamagePopup.Suppressed = false;
            Loc.ForceKorean = false;
            GameHUD.AutoPlayActive = false;
            LoopManager.SkipLobbyAfterStageClear = false;
            LoopManager.BotStartAtBoss = false;
            LoopManager.ForceTestEvents = false;
            RoomController.ForceNpcForTest = false;
            Application.logMessageReceived -= OnLogMessage;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            PlayerActor.EnemyKilled -= OnEnemyKilled;
            _log?.Dispose();
            _events?.Dispose();
        }

        // ===================== 이벤트 기록(JSONL) =====================
        // 텍스트 로그는 판 수가 많으면 상세 내용을 끄지만, 이 파일엔 모든 판의 모든 이벤트를 한 줄에 하나씩 남긴다(분석용).
        // 모든 줄 공통: ev(종류), run(판), turn(판 누적 턴), stage, try(이 스테이지 시도 번호), room, lv, hp, maxhp, atk, crit, gold.
        // ev 종류: run_start / lobby(구매 내역 한 번에) / room_clear / levelup / event / death / stage_clear / run_end

        private StreamWriter _events;

        private void Ev(string type, params (string Key, object Value)[] fields)
        {
            if (_events == null || _run == null)
                return;
            var sb = new StringBuilder(256);
            sb.Append("{\"ev\":").Append(Json(type));
            sb.Append(",\"run\":").Append(_run.Index).Append(",\"turn\":").Append(_run.TotalTurns);
            sb.Append(",\"stage\":").Append(StageProgress.CurrentStage);
            sb.Append(",\"try\":").Append(StageProgress.AttemptsThisStage);
            if (_room != null)
                sb.Append(",\"room\":").Append(Json(_room.RoomName));
            if (_player != null && _player.Stats != null)
            {
                var st = _player.Stats;
                sb.Append(",\"lv\":").Append(_player.Levels.Level)
                  .Append(",\"hp\":").Append(Json(st.CurrentHealth)).Append(",\"maxhp\":").Append(Json(st.MaxHealth))
                  .Append(",\"atk\":").Append(Json(st.AttackPower)).Append(",\"crit\":").Append(Json(st.CriticalChanceRate));
            }
            sb.Append(",\"gold\":").Append(GoldWallet.Gold);
            foreach (var (key, value) in fields)
                sb.Append(',').Append(Json(key)).Append(':').Append(Json(value));
            sb.Append('}');
            _events.WriteLine(sb.ToString());
        }

        private static string Json(object value)
        {
            switch (value)
            {
                case null: return "null";
                case bool b: return b ? "true" : "false";
                case int i: return i.ToString(CultureInfo.InvariantCulture);
                case float f: return Math.Round(f, 3).ToString(CultureInfo.InvariantCulture);
                case double d: return Math.Round(d, 3).ToString(CultureInfo.InvariantCulture);
                case string str:
                    return "\"" + str.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
                case System.Collections.IDictionary dict:
                {
                    var parts = new List<string>();
                    foreach (System.Collections.DictionaryEntry e in dict)
                        parts.Add(Json(e.Key.ToString()) + ":" + Json(e.Value));
                    return "{" + string.Join(",", parts) + "}";
                }
                case System.Collections.IEnumerable list:
                {
                    var parts = new List<string>();
                    foreach (var item in list)
                        parts.Add(Json(item));
                    return "[" + string.Join(",", parts) + "]";
                }
                default: return Json(value.ToString());
            }
        }

        private void Detail(string message)
        {
            if (DetailedLog)
                Log(message);
        }

        private void Log(string message)
        {
            var t = Time.realtimeSinceStartup - _sessionStartTime;
            _log?.WriteLine($"[{t,7:0.0}s] {message}");
        }

        /// <summary>새 판 시작 - 저장 초기화 후 타이틀부터(첫 판은 이미 타이틀에서 시작하므로 씬 로드 생략).</summary>
        private void BeginRun()
        {
            SaveReset.ResetAll();
            System.Array.Clear(Inventory.ObtainedCount, 0, ItemInfo.Count);
            System.Array.Clear(Inventory.UsedCount, 0, ItemInfo.Count);

            _run = new RunResult { Index = _results.Count + 1 };
            BossBrain.PatternResolveCount = 0;
            BossBrain.EnrageCount = 0;
            EnemyActor.HealCount = 0;
            EnemyActor.ChargeCount = 0;
            EnemyActor.ChargeHitCount = 0;
            EnemyActor.BlinkCount = 0;
            EnemyActor.KnightReadCount = 0;
            EnemyActor.KnightSlashCount = 0;
            EnemyActor.KnightSlashHitCount = 0;
            EnemyActor.KnightEchoCount = 0;
            EnemyActor.KnightEchoHitCount = 0;
            RoomController.KnightSpawnCount = 0;
            RoomController.KnightKillCount = 0;
            CharacterStats.KnightMemoryReadCount = 0;
            RoomController.OgreFallCount = 0;
            RoomController.GolemCrystalBreakCount = 0;
            RoomController.GolemBlastKillCount = 0;
            RoomController.GolemRubbleBreakCount = 0;
            BossBrain.BoarCrashCount = 0;
            RoomController.BoarDeadlineKillCount = 0;
            RoomController.OgreHoleFillCount = 0;
            RoomController.DoomTransferCount = 0;
            RoomController.DoomOrbHitCount = 0;
            RoomController.OgreCollapseKillCount = 0;
            System.Array.Clear(RoomController.GimmickKills, 0, RoomController.GimmickKills.Length);
            System.Array.Clear(RoomController.MirrorPhaseKills, 0, RoomController.MirrorPhaseKills.Length);
            RoomController.PlayerCrackCount = 0;
            RoomController.SplitCount = 0;
            RoomController.PuzzleClearCount = 0;
            BossBrain.PatternHitCount = 0;
            RoomController.EventTriggeredCount = 0;
            _lastEventCount = 0;
            _runStartTime = Time.realtimeSinceStartup;
            _attemptTurns = 0;
            _roomTurns = 0;
            _stageDeaths = 0;
            _stageTurns = 0;
            _enteredStage = StageProgress.CurrentStage;
            _lastGold = GoldWallet.Gold;
            _lastKnownLevel = 1;
            _runEnding = false;

            Detail("");
            Detail($"########## {_run.Index}판 시작 (저장 데이터 초기화됨) ##########");
            Ev("run_start");

            if (_stageTest)
            {
                var testCase = _testCases[Mathf.Min(_results.Count / TrialsPerCase, _testCases.Count - 1)];
                _run.TestStage = testCase.Stage;
                _run.TestPower = testCase.Power;
                _run.TestScale = testCase.Scale;
                GameBootstrap.BossScaleForBotTest = testCase.Scale;
                ApplyPrefs(_reference[testCase.Power], testCase.Stage);
                if (_relicTest)
                    PrepareRelicTrial(_relicCases[Mathf.Min(_results.Count / TrialsPerCase, _relicCases.Count - 1)]);
                _enteredStage = StageProgress.CurrentStage;
                _lastGold = GoldWallet.Gold;
                if (_results.Count > 0)
                {
                    _lastScene = null;
                    SceneManager.LoadScene("Main");
                }
                return;
            }

            if (_results.Count > 0)
            {
                _lastScene = null;
                SceneManager.LoadScene("Title");
            }
        }

        /// <summary>유물 테스트 한 시도 준비 - 그 유물 하나만, 아이템은 가질 수 있는 만큼, 누적 사망 20·이 층 사망 3.</summary>
        private void PrepareRelicTrial(RelicType? relic)
        {
            _run.TestRelic = relic;
            Prefs.SetInt("LoopRogue_TotalDeaths", 20);
            Prefs.SetInt("LoopRogue_StageDeaths", 3);
            Prefs.Save();
            LoopRecord.Reload();
            if (relic.HasValue)
                Relics.GrantForTest(relic.Value);
            Inventory.Reload();
            for (var i = 0; i < ItemInfo.Count; i++)
                while (Inventory.CanHold((ItemType)i))
                    Inventory.Give((ItemType)i);
            _relicMarkStart = (int[])Relics.Triggered.Clone();
            _run.ErrorsAtStart = _errorCount;
        }

        /// <summary>유물 테스트 - 에러·예외를 센다(시도별로 나눠 결과표에, 경우마다 첫 메시지 하나).</summary>
        private void OnLogMessage(string message, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception)
                return;
            _errorCount++;
            var key = _run?.TestRelic?.ToString() ?? "(유물 없음)";
            if (!_firstErrorByCase.ContainsKey(key))
            {
                var where = stackTrace?.Split('\n').FirstOrDefault(l => l.Contains("LoopRogue")) ?? "";
                _firstErrorByCase[key] = (message.Length > 160 ? message.Substring(0, 160) : message) + " @ " + where.Trim();
            }
        }

        // ===================== 층 입장 상태 저장/불러오기 =====================

        private static IEnumerable<(string Key, bool IsFloat)> SaveKeys()
        {
            foreach (var k in new[] { "Gold", "CurrentStage", "StageAttempts", "Run_HasSaved", "Run_Level", "Run_Exp", "Run_ExpToNext",
                         "Potion_AttackCount", "Potion_HealthCount", "Potion_CriticalCount" })
                yield return ("LoopRogue_" + k, false);
            foreach (ItemSlot slot in Enum.GetValues(typeof(ItemSlot)))
            {
                yield return ($"LoopRogue_Equip_{slot}", false);
                yield return ($"LoopRogue_GachaPulls_{slot}", false);
                yield return ($"LoopRogue_EquipEnhanceExp_{slot}", false);
            }
            foreach (var k in new[] { "AttackPower", "MaxHealth", "CurrentHealth", "CriticalChance", "PermAttack", "PermHealth", "PermCritical",
                         "DamageReduction", "LifeSteal", "RoomShield", "KillHeal", "ExpBonus", "GoldBonus" })
                yield return ("LoopRogue_Run_" + k, true);
        }

        private static Dictionary<string, object> CapturePrefs()
        {
            Prefs.Save();
            var d = new Dictionary<string, object>();
            foreach (var (key, isFloat) in SaveKeys())
            {
                if (!Prefs.HasKey(key))
                    continue;
                d[key] = isFloat ? (object)Prefs.GetFloat(key) : Prefs.GetInt(key);
            }
            return d;
        }

        /// <summary>저장을 전부 지우고 기준 상태를 써넣은 뒤 각 저장 클래스가 다시 읽게 한다(SaveReset.ResetAll과 같은 순서).</summary>
        private static void ApplyPrefs(Dictionary<string, object> prefs, int stage)
        {
            GameSettings.Preserve(() => Prefs.DeleteAll());
            foreach (var pair in prefs)
            {
                if (pair.Value is float f)
                    Prefs.SetFloat(pair.Key, f);
                else
                    Prefs.SetInt(pair.Key, (int)pair.Value);
            }
            Prefs.SetInt(StageProgress.AttemptsKey, 0);
            Prefs.SetInt(StageProgress.StageKey, stage); // 한 층 앞 상태로 시험할 땐 층만 바꿔 끼운다
            Prefs.Save();
            GoldWallet.Reload();
            EquipmentWallet.Reload();
            StatPotionWallet.Reload();
            StageProgress.Reload();
            GachaSystem.Reload();
            Relics.Reload();
            LobbyQuests.Reload();
            RunQuest.Reload();
            LoopRecord.Reload();
            Codex.Reload();
            Achievements.Reload();
            SlotMachine.Reload();
            RunProgress.Reload();
        }

        private static float Stat(Dictionary<string, object> prefs, string key) =>
            prefs.TryGetValue("LoopRogue_Run_" + key, out var v) ? (float)v : 0f;

        /// <summary>일반 모드 종료 시 - 층마다 입장 상태들 중 전투력(공격력 × 최대체력) 중앙값인 판 하나를 기준으로 저장.</summary>
        private void WriteReference()
        {
            var lines = new List<string>();
            foreach (var group in _entrySnapshots.GroupBy(e => e.Stage).OrderBy(g => g.Key))
            {
                var sorted = group.ToList();
                var byAtk = sorted.OrderBy(e => Stat(e.Prefs, "AttackPower")).Select(e => e.Run).ToList();
                var byHp = sorted.OrderBy(e => Stat(e.Prefs, "MaxHealth")).Select(e => e.Run).ToList();
                var mid = sorted.Count / 2;
                var pick = sorted.OrderBy(e => Math.Abs(byAtk.IndexOf(e.Run) - mid) + Math.Abs(byHp.IndexOf(e.Run) - mid)).First();
                if (pick.Prefs.Count == 0)
                    lines.Add($"{group.Key}\t-\t-\t-"); // 1층 = 완전히 새로 시작한 상태(저장된 키가 하나도 없음)
                foreach (var pair in pick.Prefs)
                    lines.Add($"{group.Key}\t{pair.Key}\t{(pair.Value is float ? "f" : "i")}\t{Convert.ToString(pair.Value, CultureInfo.InvariantCulture)}");
                Log($"기준 상태 {group.Key}층: {pick.Run}판 입장 시점(입장 {sorted.Count}판 중 공격력·최대HP 순위가 둘 다 중앙에 가장 가까운 판) - " +
                    $"Lv{PrefText(pick.Prefs, "LoopRogue_Run_Level")} 공격력 {PrefText(pick.Prefs, "LoopRogue_Run_AttackPower")} " +
                    $"최대HP {PrefText(pick.Prefs, "LoopRogue_Run_MaxHealth")}");
            }
            var dir = Path.Combine(Application.dataPath, "..", "BotLogs");
            File.WriteAllLines(Path.Combine(dir, ReferenceFileName), lines, new UTF8Encoding(false));
        }

        private static string PrefText(Dictionary<string, object> prefs, string key) =>
            prefs.TryGetValue(key, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture) : "-";

        private bool LoadReference(string file)
        {
            if (!File.Exists(file))
                return false;
            foreach (var line in File.ReadAllLines(file))
            {
                var parts = line.Split('\t');
                if (parts.Length != 4)
                    continue;
                var stage = int.Parse(parts[0], CultureInfo.InvariantCulture);
                if (!_reference.TryGetValue(stage, out var d))
                    _reference[stage] = d = new Dictionary<string, object>();
                if (parts[1] == "-")
                    continue;
                d[parts[1]] = parts[2] == "f"
                    ? (object)float.Parse(parts[3], CultureInfo.InvariantCulture)
                    : int.Parse(parts[3], CultureInfo.InvariantCulture);
            }
            if (_relicTest)
            {
                var stage = _reference.ContainsKey(RelicTestStage) ? RelicTestStage : _reference.Keys.Where(k => k <= RelicTestStage).DefaultIfEmpty(0).Max();
                if (stage <= 0)
                    return false;
                _relicCases.Add(null); // 유물 없음 - 비교 기준
                foreach (RelicType r in Enum.GetValues(typeof(RelicType)))
                    if (!Relics.IsEndlessRelic(r))
                        _relicCases.Add(r);
                foreach (var _ in _relicCases)
                    _testCases.Add((stage, stage, 1f));
                return true;
            }
            if (_bossTrial)
            {
                var power = _reference.ContainsKey(_bossTrialStage + 1) ? _bossTrialStage + 1 : _bossTrialStage;
                if (_reference.ContainsKey(power))
                    _testCases.Add((_bossTrialStage, power, 1f));
                return _testCases.Count > 0;
            }
            foreach (var stage in _reference.Keys.OrderBy(k => k))
            {
                if (_sweep)
                {
                    if (!TargetDeaths.ContainsKey(stage))
                        continue;
                    foreach (var scale in SweepScales)
                        _testCases.Add((stage, stage, scale));
                    continue;
                }
                foreach (var offset in TestPowerOffsets)
                {
                    if (_reference.ContainsKey(stage + offset))
                        _testCases.Add((stage, stage + offset, 1f));
                }
            }
            return _testCases.Count > 0;
        }

        private void Update()
        {
            if (_sessionFinished)
                return;

            if (_runEnding)
            {
                _runEnding = false;
                if (_results.Count >= SessionRuns)
                    FinishSession("요청한 판 수 완료");
                else
                    BeginRun();
                return;
            }

            TrackGold();

            if (Time.realtimeSinceStartup - _sessionStartTime > MaxRealSeconds)
            {
                EndRun($"전체 시간 제한({MaxRealSeconds:0}초) 도달", false);
                FinishSession("시간 제한");
                return;
            }

            var scene = SceneManager.GetActiveScene().name;
            if (scene != _lastScene)
            {
                _lastScene = scene;
                _sceneHandled = false;
                _player = null;
                _room = null;
                _hud = null;
                _lastRoomName = null;
                _sceneLoads++;
                DisableRendering();
            }

            switch (scene)
            {
                case "Title":
                    if (!_sceneHandled)
                    {
                        _sceneHandled = true;
                        SceneManager.LoadScene(_stageTest ? "Main" : "Lobby");
                    }
                    break;
                case "Lobby":
                    if (!_sceneHandled)
                    {
                        _sceneHandled = true;
                        DoShopping();
                        // 사망은 제자리 쇼핑(LobbyTripInPlace)이라 실제 로비는 판 시작/스테이지 클리어 직후 = 새 층 입장 때뿐.
                        if (!_stageTest)
                        {
                            var prefs = CapturePrefs();
                            _entrySnapshots.Add((_run.Index, StageProgress.CurrentStage, prefs));
                            Ev("stage_enter", ("prefs", prefs));
                        }
                        SceneManager.LoadScene("Main");
                    }
                    break;
                case "Main":
                    UpdateMain();
                    break;
            }
        }

        /// <summary>스테이지 클리어 후 Main → Main으로 바로 다시 띄우면 씬 이름이 안 바뀌어서, 로드 이벤트로 "새 씬"을 알린다.</summary>
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => _lastScene = null;

        private void TrackGold()
        {
            var gold = GoldWallet.Gold;
            if (gold > _lastGold)
                _run.GoldEarned += gold - _lastGold;
            _lastGold = gold;
        }

        // ===================== 로비 =====================

        // 이번 로비 방문의 구매 기록(이벤트 로그용) - BuyGacha/BuyPotion이 채운다.
        private readonly List<Dictionary<string, object>> _purchases = new List<Dictionary<string, object>>();

        /// <summary>특성 빌드대로 남은 포인트를 쓴다 - 첫 갈래를 1→5칸 다 찍은 뒤 두 번째 갈래, 다음 칸을 못 사면 멈춘다.</summary>
        private void LearnBotTraits()
        {
            if (_traitBuild < 0)
                return;
            var (_, _, first, second) = TraitBuilds[_traitBuild];
            var learned = new List<string>();
            foreach (var branch in new[] { first, second })
            {
                for (var tier = 0; tier < Traits.TierCount; tier++)
                {
                    var def = Traits.At(branch, tier);
                    if (def == null || Traits.Has(def.Type))
                        continue;
                    if (!Traits.Learn(def))
                        goto Done; // 포인트가 모자라다 - 다음 로비에
                    learned.Add(def.Name);
                }
            }
            Done:
            if (learned.Count > 0)
            {
                Detail($"[특성] {string.Join(", ", learned)} 배움 | 남은 {Traits.FreePoints}/{Traits.EarnedPoints} (보스 {Traits.BossPoints} · 정예 {Traits.ElitePoints})");
                Ev("traits", ("learned", learned), ("free", Traits.FreePoints), ("earned", Traits.EarnedPoints),
                    ("boss_points", Traits.BossPoints), ("elite_points", Traits.ElitePoints));
            }
        }

        private void DoShopping()
        {
            LearnBotTraits();
            UseLobbyNpcs();
            var goldBefore = GoldWallet.Gold;
            var bought = new List<string>();
            _purchases.Clear();

            // 가챠(10연차 되면 10연차)와 영약을 번갈아 산다 - 한 바퀴 돌며 아무것도 못 사면 종료.
            var steps = new Func<string>[]
            {
                () => BuyGacha(ItemSlot.Weapon),
                () => BuyPotion(PotionType.Attack, "공격력영약"),
                () => BuyGacha(ItemSlot.Armor),
                () => BuyPotion(PotionType.Health, "체력영약"),
                () => BuyGacha(ItemSlot.Accessory),
                () => BuyPotion(PotionType.Critical, "치명타영약"),
            };

            var safety = 0;
            bool anyThisRound;
            do
            {
                anyThisRound = false;
                foreach (var step in steps)
                {
                    var result = step();
                    if (result == null)
                        continue;
                    bought.Add(result);
                    anyThisRound = true;
                }
            } while (anyThisRound && ++safety < 500);

            var summary = bought.GroupBy(b => b).Select(g => $"{g.Key}x{g.Count()}");
            Detail($"[로비] 스테이지 {StageProgress.CurrentStage} | 골드 {goldBefore} → {GoldWallet.Gold} | 구매: {string.Join(", ", summary)}");
            Detail($"       장비: {EquipLine()} | 상점Lv: 검{GachaSystem.GetShopLevel(ItemSlot.Weapon)}/갑옷{GachaSystem.GetShopLevel(ItemSlot.Armor)}/반지{GachaSystem.GetShopLevel(ItemSlot.Accessory)}" +
                $" | 영약: 공{StatPotionWallet.GetCount(PotionType.Attack)}/체{StatPotionWallet.GetCount(PotionType.Health)}/치{StatPotionWallet.GetCount(PotionType.Critical)}");
            _lastGold = GoldWallet.Gold;

            var equip = new Dictionary<string, object>();
            var shopLv = new Dictionary<string, object>();
            foreach (ItemSlot slot in Enum.GetValues(typeof(ItemSlot)))
            {
                var g = EquipmentWallet.GetEquipped(slot);
                equip[slot.ToString()] = g.HasValue ? g.Value.ToString() : null;
                shopLv[slot.ToString()] = GachaSystem.GetShopLevel(slot);
            }
            Ev("lobby", ("gold_before", goldBefore), ("spent", goldBefore - GoldWallet.Gold), ("buys", _purchases.ToList()),
                ("equip", equip), ("shop_lv", shopLv),
                ("potions", new Dictionary<string, object>
                {
                    { "Attack", StatPotionWallet.GetCount(PotionType.Attack) },
                    { "Health", StatPotionWallet.GetCount(PotionType.Health) },
                    { "Critical", StatPotionWallet.GetCount(PotionType.Critical) },
                }));
        }

        /// <summary>쇼핑 전에 - 시간지기 노인 보상 받기, 슬롯 이용권 전부 돌리기(이용권 판은 공짜라 기댓값이 이득). 뽑기권은 GachaSystem.Pull이
        /// 골드보다 먼저 쓰므로 따로 할 일이 없다.</summary>
        private void UseLobbyNpcs()
        {
            if (LobbyQuests.PendingCount > 0)
            {
                var claimed = LobbyQuests.ClaimAll();
                _run.LobbyQuestGold += claimed;
                Detail($"[로비] 시간지기 노인 보상 +{claimed}골드");
                Ev("lobby_quest", ("gold", claimed));
            }

            var spins = 0;
            var payout = 0;
            while (SlotMachine.Tickets > 0 && spins < 1000)
            {
                var result = SlotMachine.Spin(false);
                if (result == null || !result.Value.UsedTicket)
                    break;
                spins++;
                payout += result.Value.Payout;
            }
            if (spins > 0)
            {
                _run.SlotTicketSpins += spins;
                _run.SlotTicketPayout += payout;
                Detail($"[로비] 슬롯 이용권 {spins}장 → 당첨금 {payout}골드");
                Ev("slot_tickets", ("spins", spins), ("payout", payout));
            }
        }

        private void RecordPull(string kind, ItemSlot slot, int cost, IEnumerable<GachaResult> results)
        {
            var list = results.ToList();
            _purchases.Add(new Dictionary<string, object>
            {
                { "kind", kind }, { "slot", slot.ToString() }, { "cost", cost },
                { "grades", list.Select(r => r.Grade.ToString()).ToList() },
                { "equipped", list.Where(r => r.Equipped).Select(r => r.Grade.ToString()).ToList() },
            });
        }

        private string BuyGacha(ItemSlot slot)
        {
            var name = EquipmentData.Templates[slot].BaseName;
            if (GachaSystem.Tickets > 0) // 상인에게 산 뽑기권 먼저(Pull이 골드 대신 1장 쓴다)
            {
                var free = GachaSystem.Pull(slot);
                if (free == null)
                    return null;
                RecordPull("ticket", slot, 0, new[] { free.Value });
                _run.SinglePulls[(int)slot]++;
                return $"{name}뽑기권";
            }

            var multiCost = GachaSystem.GetMultiPullCost(slot);
            if (GoldWallet.Gold >= multiCost)
            {
                var multi = GachaSystem.PullMulti(slot);
                if (multi == null)
                    return null;
                RecordPull("multi", slot, multiCost, multi);
                _run.MultiPulls[(int)slot]++;
                _run.GoldSpentGacha += multiCost;
                return $"{name}10연차";
            }

            var cost = GachaSystem.GetPullCost(slot);
            var single = GachaSystem.Pull(slot);
            if (single == null)
                return null;
            RecordPull("single", slot, cost, new[] { single.Value });
            _run.SinglePulls[(int)slot]++;
            _run.GoldSpentGacha += cost;
            return $"{name}뽑기";
        }

        private string BuyPotion(PotionType type, string label)
        {
            var cost = StatPotionWallet.GetNextCost(type);
            if (!StatPotionWallet.IsUnlocked(type) || !StatPotionWallet.TryBuy(type))
                return null;
            _run.GoldSpentPotion += cost;
            _purchases.Add(new Dictionary<string, object>
            {
                { "kind", "potion" }, { "type", type.ToString() }, { "cost", cost }, { "count", StatPotionWallet.GetCount(type) },
            });
            return label;
        }

        private static string EquipLine()
        {
            var parts = new List<string>();
            foreach (ItemSlot slot in Enum.GetValues(typeof(ItemSlot)))
            {
                var grade = EquipmentWallet.GetEquipped(slot);
                parts.Add(grade.HasValue ? EquipmentData.DisplayName(slot, grade.Value) : $"{EquipmentData.Templates[slot].BaseName}(없음)");
            }
            return string.Join(" ", parts);
        }

        // ===================== Main =====================

        private void UpdateMain()
        {
            if (_player == null)
            {
                _player = FindFirstObjectByType<PlayerActor>();
                _room = FindFirstObjectByType<RoomController>();
                _hud = FindFirstObjectByType<GameHUD>();
                if (_player == null || _room == null || _hud == null || _player.Stats == null)
                    return;
                DisableRendering(); // GameBootstrap.RebuildInPlace로 씬 로드 없이 다시 지은 경우에도

                if (_room.Stage != _enteredStage)
                {
                    _enteredStage = _room.Stage;
                    _stageDeaths = 0;
                    _stageTurns = 0;
                }
                _attemptTurns = 0;
                Detail($"[입장] 스테이지 {_room.Stage} | {StatLine()}");
            }

            _frameWatch.Restart();
            while (_frameWatch.Elapsed.TotalMilliseconds < FrameBudgetMs)
            {
                if (!StepMain())
                    break;
            }
            _simMs += _frameWatch.Elapsed.TotalMilliseconds;
            _simFrames++;
        }

        /// <summary>봇은 화면을 안 보니 카메라와 UI 그리기를 끈다(게임 로직/HUD 상태는 GameObject 활성 여부로 돌아가서 영향 없음).
        /// 씬이 바뀔 때마다 새로 만들어지므로 매번 다시 끈다.</summary>
        private static void DisableRendering()
        {
            DisabledByBot.RemoveAll(b => b == null);
            foreach (var cam in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                Disable(cam);
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                Disable(canvas);
        }

        private static void Disable(Behaviour b)
        {
            if (!b.enabled)
                return;
            b.enabled = false;
            DisabledByBot.Add(b); // 인계할 때 봇이 끈 것만 다시 켠다(게임이 원래 꺼둔 건 그대로)
        }

        /// <summary>인계 - 봇을 끄고 화면·연출을 되돌린 뒤 지금 상태 그대로 사람에게 넘긴다.</summary>
        private void HandOff(string reason)
        {
            if (_sessionFinished)
                return;
            _sessionFinished = true;
            Log($"인계: {reason} | {StatLine()}");
            Debug.Log($"[AutoPlayBot] 인계 - {reason}");

            foreach (var b in DisabledByBot)
                if (b != null)
                    b.enabled = true;
            DisabledByBot.Clear();
            QualitySettings.vSyncCount = _savedVSync;
            Application.targetFrameRate = _savedTargetFrameRate;
            Application.runInBackground = _savedRunInBackground;
            UnityEditor.EditorPrefs.SetBool(EnabledPrefKey, false);
            UnityEditor.EditorPrefs.SetString(ModePrefKey, "");
            // 봇 표시를 지금 바로 끈다(OnDestroy는 프레임 끝) - 아래에서 새로 까는 보스방이 사람용으로 지어지게
            DamagePopup.Suppressed = false;
            Loc.ForceKorean = false;
            GameHUD.AutoPlayActive = false;
            LoopManager.SkipLobbyAfterStageClear = false;
            Destroy(gameObject);

            // 봇이 지나간 방은 카메라가 꺼진 채(Camera.main == null) 깔려서 카메라 따라가기가 없고 바닥도 단색이다 → 그 방에 두면
            // 플레이어가 화면 밖이라 안 보이고 조작도 안 되는 것처럼 보였다(10-14 사용자). 출구를 밟은 것처럼 보스방을 새로 깔아 넘긴다.
            if (_handoff && _room != null && !_room.IsBossRoom)
                _room.Loop?.AdvanceToNextRoom();
            _room?.ShowMessage($"봇 인계: {reason}");

            // 메뉴로 시작하면 키보드 포커스가 Game 창이 아닌 채로 남아 인계 뒤 키가 안 먹을 수 있다(10-14 사용자) - Game 창에 포커스.
            UnityEditor.EditorApplication.ExecuteMenuItem("Window/General/Game");
            // 그래도 안 움직이면 원인을 바로 보게 - 플레이어 행동 조건(CanAct)을 하나씩 남긴다.
            if (_player != null)
            {
                var state = $"CanAct={_player.CanAct} | 입력잠금={_room?.IsInputLocked} 레벨업선택중={_player.Levels?.IsChoosingUpgrade} 사망={_player.Stats?.IsDead} " +
                            $"일시정지={PauseMenu.BlocksInput} 인벤토리={InventoryUI.IsOpen} 대화창={NpcDialogUI.BlocksInput}";
                Log($"인계 직후 상태: {state}");
                Debug.Log($"[AutoPlayBot] 인계 직후 상태: {state}");
            }
        }

        /// <summary>한 번의 판단/행동. 계속 진행해도 되면 true, 이번 프레임은 그만(씬 전환 등)이면 false.</summary>
        private bool StepMain()
        {
            if (_runEnding || _player == null || _hud == null)
                return false;

            _lastKnownLevel = _player.Levels.Level;

            if (!_runsReachedStage.TryGetValue(StageProgress.CurrentStage, out var reached))
                _runsReachedStage[StageProgress.CurrentStage] = reached = new HashSet<int>();
            reached.Add(_run.Index);

            if (RoomController.RoomClearCount != _lastRoomClearCount)
            {
                _lastRoomClearCount = RoomController.RoomClearCount;
                OnRoomCleared();
            }

            if (_room.RoomName != _lastRoomName)
            {
                _roomDamageStart = CharacterStats.IncomingDamageTotal;
                if (_lastRoomName != null && !_player.Stats.IsDead)
                {
                    Detail($"  방 클리어: {_lastRoomName} ({_roomTurns}턴, HP {_player.Stats.CurrentHealth:0}/{_player.Stats.MaxHealth:0}, Lv{_player.Levels.Level})");
                    Ev("room_clear", ("cleared", _lastRoomName), ("room_turns", _roomTurns));
                }
                _lastRoomName = _room.RoomName;
                _slimeBadLines.Clear();
                _slimeWaitLine = null;
                _clearedCurrentRoom = false;
                _roomTurns = 0;
                _turnsSinceProgress = 0;
                _lastEnemyHealthSum = float.MaxValue;
                _recentMaps.Clear();
                _recentDecisions.Clear();
                if (LogMapOnRoomStart && DetailedLog)
                    Log(RenderMap("방 시작"));
            }

            if (_room.Npc != null && _room.Npc != _npcSeen)
            {
                _npcSeen = _room.Npc;
                _npcTurns = 0;
                if (_room.Npc.Type == NpcType.Merchant)
                    _run.MerchantsMet++;
                else if (_room.Npc.Type == NpcType.Wanderer)
                    _run.WanderersMet++;
                else if (_room.Npc.Type == NpcType.Blacksmith)
                    _run.SmithsMet++;
                else if (_room.Npc.Type == NpcType.RelicDealer)
                    _run.RelicDealersMet++;
                else
                    _run.CurseNpcsMet++;
            }

            var options = _hud.PendingUpgradeOptions;
            if (options != null)
            {
                PickUpgrade(options);
                return true;
            }

            var relics = _hud.PendingRelicOptions;
            if (relics != null)
            {
                PickRelic(relics);
                return true;
            }

            if (_hud.IsDeathChoiceOpen)
            {
                OnDeath();
                return false; // 로비로 씬 전환(또는 판 종료)
            }

            if (_hud.IsStageClearOpen)
            {
                OnStageClear();
                return false;
            }

            // 인계 모드 - 목표 층 마지막 일반 방(방10)을 클리어하고 레벨업/유물 고르기까지 끝나면 그 자리에서 넘긴다.
            if (_handoff && _clearedCurrentRoom && !_room.IsBossRoom && StageProgress.CurrentStage == _handoffStage
                && _room.RoomName != null && _room.RoomName.EndsWith("-10"))
            {
                HandOff($"{_handoffStage}층 방10 클리어 - {BossBrain.BossName(_handoffStage)} 보스방 입구에서 시작");
                return false;
            }

            if (!_player.CanAct)
                return false;

            if (_attemptTurns >= MaxTurnsPerAttempt)
            {
                Log($"  !! {_room.RoomName}에서 한 시도가 {MaxTurnsPerAttempt}턴을 넘김 - 끼임 의심 | {StatLine()}");
                Log(RenderMap("끼인 순간"));
                Log($"    이벤트 칸: {(_room.Event != null ? $"{_room.Event.DisplayName} ({_room.Event.GridPos.x},{_room.Event.GridPos.y})" : "없음")} | 이 방 턴 {_roomTurns}");
                Log($"    최근 봇 판단: {string.Join(" → ", _recentDecisions)}");
                EndRun("한 시도에서 턴 제한 초과(길찾기/진행 막힘 의심)", false);
                return false;
            }

            var enemyHealthSum = _room.Enemies.Where(e => e != null && !e.Stats.IsDead).Sum(e => e.Stats.CurrentHealth);
            if (enemyHealthSum < _lastEnemyHealthSum)
                _turnsSinceProgress = 0;
            else
                _turnsSinceProgress++;
            _lastEnemyHealthSum = enemyHealthSum;

            TalkToNpcIfNear(); // 턴을 안 쓰는 행동이라 그대로 이어서 움직인다

            var decisionPos = _player.GridPos;
            if (TryUseItemBot())
            {
                // 아이템을 썼다(턴 소모)
            }
            else if (_player.RootedTurns > 0)
            {
                // 거미줄 속박 중엔 이동/대시가 안 된다(BotAct가 아무것도 안 하고 끝나서 같은 판단만 반복하게 됨) -
                // 회전 베기 > 붙은 몹 공격 > 대기.
                _run.RootedTurns++;
                if (!TryUseSkill())
                    ActWhileRooted();
            }
            else if (!TryUseSkill())
            {
                var dir = ChooseDirection();
                if (dir.HasValue)
                    _player.BotAct(dir.Value);
                else
                {
                    _player.BotWait(); // 움직일 수 있는 칸이 전부 예고 칸이면 제자리 대기(저격 2발 등)
                    _run.Waits++;
                }
            }
            _recentDecisions.Enqueue($"{_lastDecision}@({decisionPos.x},{decisionPos.y})");
            while (_recentDecisions.Count > 16)
                _recentDecisions.Dequeue();
            if (RoomController.EventTriggeredCount != _lastEventCount)
            {
                _lastEventCount = RoomController.EventTriggeredCount;
                _run.Events[(int)RoomController.LastEventType]++;
                Detail($"  이벤트: {EventNames[(int)RoomController.LastEventType]} ({_room.RoomName})");
                Ev("event", ("type", RoomController.LastEventType.ToString()));
            }
            _run.ShieldBlocks += PlayerActor.ShieldBlockCount - _lastShieldBlocks;
            _lastShieldBlocks = PlayerActor.ShieldBlockCount;
            _run.BombExplosions += RoomController.BombExplosionCount - _lastBombExplosions;
            _run.BombHits += RoomController.BombPlayerHitCount - _lastBombHits;
            _lastBombExplosions = RoomController.BombExplosionCount;
            _lastBombHits = RoomController.BombPlayerHitCount;
            RememberMap();
            _hpHistory.Add(_player.Stats.CurrentHealth);
            if (_hpHistory.Count > 3)
                _hpHistory.RemoveAt(0);
            _run.TotalTurns++;
            _attemptTurns++;
            _roomTurns++;
            _stageTurns++;
            return true;
        }

        // ---- NPC(방 클리어 후 등장) - 출구로 가기 전에 옆으로 가서 말을 건다 ----
        private const int NpcGiveUpTurns = 40; // 이 턴 안에 못 닿으면 포기하고 출구로
        private NpcActor _npcSeen;    // 등장 통계를 센 NPC
        private NpcActor _npcHandled; // 이미 말을 걸었거나 포기한 NPC
        private int _npcTurns;

        private bool NpcPending => _room.Npc != null && _room.Npc != _npcHandled && _npcTurns < NpcGiveUpTurns;

        private void TalkToNpcIfNear()
        {
            if (!NpcPending)
                return;
            _npcTurns++;
            var npc = _room.FindNpcNear(_player.GridPos);
            if (npc == null)
                return;

            _npcHandled = npc;
            _run.NpcTalks++;
            var goldBefore = GoldWallet.Gold;
            var hadQuest = RunQuest.Active;
            var cursesBefore = Curses.ActiveDeals.Count;
            var npcType = npc.Type;
            var npcName = npc.DisplayName; // 그림자 거래상은 계약하면 바로 사라진다
            var bought = npc.BotInteract(_player);
            if (npcType == NpcType.Blacksmith && Blacksmith.Current == Blacksmith.Stage.Done && _run.SmithForgeStage == 0)
                _run.SmithForgeStage = _room.Stage;
            var cursed = Curses.ActiveDeals.Count > cursesBefore;
            if (cursed)
                _run.CursesTaken++;
            if (npcType == NpcType.RelicDealer)
                _run.RelicDraws += bought.Count; // 마석 상인 - 상인 구매 통계와 따로
            else
                foreach (var (kind, _, price) in bought)
                {
                    _run.MerchantBuys[(int)kind]++;
                    _run.GoldSpentMerchant += price;
                }
            var accepted = npcType == NpcType.Wanderer && !hadQuest && RunQuest.Active;
            var completed = npcType == NpcType.Wanderer && hadQuest && !RunQuest.Active; // 방 10에서 보고
            if (accepted)
                _run.QuestAccepted++;
            if (completed)
                _run.QuestCompleted++;

            var what = npcType == NpcType.RelicDealer ? (bought.Count > 0 ? "유물 뽑기: " + string.Join(", ", bought.Select(b => b.Name)) : "마석 부족")
                : npcType == NpcType.Blacksmith ? $"대장장이 - {Blacksmith.Current}"
                : npcType == NpcType.Wanderer
                ? (completed ? "보고 - 의뢰 보상" : accepted ? "의뢰 수락" : "이미 의뢰 보유")
                : npcType == NpcType.Curse
                    ? (cursed ? $"계약: {Curses.ActiveDeals[Curses.ActiveDeals.Count - 1].Name}" : "거절(체력 부족)")
                    : bought.Count > 0 ? string.Join(", ", bought.Select(b => $"{b.Name}({b.Price}G)")) : "살 게 없음(골드 부족 등)";
            Detail($"  NPC: {npcName} ({_room.RoomName}) - {what} | 골드 {goldBefore} → {GoldWallet.Gold}");
            Ev("npc", ("type", npcType.ToString()), ("bought", bought.Select(b => b.Kind.ToString()).ToList()),
                ("curse", cursed ? Curses.ActiveDeals[Curses.ActiveDeals.Count - 1].Id : null),
                ("spent", goldBefore - GoldWallet.Gold), ("quest_accepted", accepted), ("quest_completed", completed));
        }

        /// <summary>봇 유물 우선순위 - 생존/전투력 순. 사냥꾼의 눈(봇은 안개와 무관), 오래된 보물지도·탐욕(경제)은 뒤로.</summary>
        private static readonly RelicType[] RelicPriority =
        {
            RelicType.SecondWind, RelicType.IronSkin, RelicType.TyrantPlate, RelicType.ChargeHorn, RelicType.Executioner,
            RelicType.SpinningBlade, RelicType.CrossCrest, RelicType.EarthHammer, RelicType.PiercingSeal, RelicType.ChainBlast,
            RelicType.Berserker, RelicType.SniperEye, RelicType.Gale, RelicType.PulseCore, RelicType.RegenMoss, RelicType.FirstStrike,
            RelicType.RecurrenceMark, RelicType.BloodHunter, RelicType.StoppedWatch, RelicType.EchoBlade, RelicType.ShadowStep, RelicType.Whirlwind,
            RelicType.EliteHunter, RelicType.SnareHunter, RelicType.PowderMaster, RelicType.AlchemistPouch, RelicType.ContractBrand,
            RelicType.BloodPact, RelicType.PhantomBanner, RelicType.CrownOfEnd, RelicType.Greed, RelicType.TreasureHunter, RelicType.HunterEye,
            RelicType.PuzzleGlove, RelicType.MerchantSeal, // 10-27 추가 - 목록에 없으면 IndexOf -1이라 맨 앞으로 골라 버린다
        };

        private void PickRelic(IReadOnlyList<RelicType> options)
        {
            var best = 0;
            for (var i = 1; i < options.Count; i++)
                if (Array.IndexOf(RelicPriority, options[i]) < Array.IndexOf(RelicPriority, options[best]))
                    best = i;
            Detail($"  유물: [{string.Join(" / ", options.Select(Relics.Name))}] → {Relics.Name(options[best])}");
            Ev("relic", ("options", options.Select(o => o.ToString()).ToList()), ("chosen", options[best].ToString()));
            _hud.ChooseRelic(best);
        }

        private void PickUpgrade(IReadOnlyList<UpgradeOption> options)
        {
            var lowHp = _player.Stats.CurrentHealth < _player.Stats.MaxHealth * 0.4f;
            var bestIndex = 0;
            var bestScore = int.MaxValue;
            for (var i = 0; i < options.Count; i++)
            {
                var score = Array.IndexOf(CardPriority, options[i].Title);
                if (score < 0) score = CardPriority.Length;
                if (lowHp && options[i].Title == "완전 회복") score = -1;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIndex = i;
                }
            }

            var chosen = options[bestIndex].Title;
            _run.LevelUps++;
            _cardPicks[chosen] = _cardPicks.TryGetValue(chosen, out var c) ? c + 1 : 1;
            Detail($"  레벨업 Lv{_player.Levels.Level}: [{string.Join(" / ", options.Select(o => o.Title))}] → {chosen}");
            Ev("levelup", ("options", options.Select(o => o.Title).ToList()), ("chosen", chosen));
            _hud.ChooseUpgrade(bestIndex);
        }

        /// <summary>일반 방 난이도 측정 - 각 층 첫 시도에서 방마다 받은 피해(최대 체력 대비)와, 마지막 방(10번)을 끝낸 순간
        /// 체력(클리어 회복 전). 목표(사용자 선택 "중간"): 마지막 방을 끝낼 때 체력 약 50%, 일반 방 사망 층마다 1~2회.</summary>
        private void OnRoomCleared()
        {
            var damage = (float)((CharacterStats.IncomingDamageTotal - _roomDamageStart) / Mathf.Max(1f, _player.Stats.MaxHealth));
            _roomDamageStart = CharacterStats.IncomingDamageTotal;
            _clearedCurrentRoom = RoomController.LastClearedRoom == _room.RoomName;
            if (RoomController.LastClearedWasBoss)
                return;

            var stage = StageProgress.CurrentStage;
            var firstTry = StageProgress.AttemptsThisStage <= 1;
            var lastRoom = RoomController.LastClearedRoom != null && RoomController.LastClearedRoom.EndsWith("-10");
            Ev("room_end", ("cleared", RoomController.LastClearedRoom), ("hp_pre_heal", RoomController.LastClearHpFraction), ("damage_frac", damage), ("first_try", firstTry));
            if (!firstTry)
                return;
            if (!_firstTryRoomDamage.TryGetValue(stage, out var list))
                _firstTryRoomDamage[stage] = list = new List<float>();
            list.Add(damage);
            if (lastRoom)
            {
                if (!_firstTryEndHp.TryGetValue(stage, out var end))
                    _firstTryEndHp[stage] = end = new List<float>();
                end.Add(RoomController.LastClearHpFraction);
            }
        }

        private void OnDeath()
        {
            if (!_room.IsBossRoom)
                _roomDeathsByStage[StageProgress.CurrentStage] = _roomDeathsByStage.TryGetValue(StageProgress.CurrentStage, out var rd) ? rd + 1 : 1;
            _run.TotalDeaths++;
            _stageDeaths++;
            _run.GoldLostDeath += _hud.LastDeathGoldPenalty;

            var bossInfo = string.Empty;
            float? bossHp = null, bossMaxHp = null, bossAtk = null;
            if (_room.IsBossRoom)
            {
                var boss = _room.Enemies.FirstOrDefault(e => e != null && e.IsBoss);
                if (boss != null)
                {
                    bossInfo = $" | 보스 남은 HP {boss.Stats.CurrentHealth:0}/{boss.Stats.MaxHealth:0} ({boss.Stats.CurrentHealth / boss.Stats.MaxHealth * 100f:0}%)";
                    bossHp = boss.Stats.CurrentHealth;
                    bossMaxHp = boss.Stats.MaxHealth;
                    bossAtk = boss.Stats.AttackPower;
                }
            }
            var alive = _room.Enemies.Where(e => e != null && !e.Stats.IsDead).ToList();
            var prevHp = _hpHistory.Count >= 2 ? _hpHistory[_hpHistory.Count - 2] : (float?)null;
            if (_room.IsBossRoom)
                _run.TestBossDeaths++;
            Ev("death", ("stage_death", _stageDeaths), ("attempt_turns", _attemptTurns), ("room_turns", _roomTurns),
                ("boss_room", _room.IsBossRoom), ("boss_hp", bossHp), ("boss_maxhp", bossMaxHp), ("boss_atk", bossAtk),
                ("hp_prev_turn", prevHp), ("penalty", _hud.LastDeathGoldPenalty),
                ("alive_melee", alive.Count(e => !e.IsBoss && !e.IsMinion && e.Kind == EnemyKind.Melee)),
                ("alive_ranged", alive.Count(e => e.Kind == EnemyKind.Ranged)),
                ("alive_shield", alive.Count(e => e.Kind == EnemyKind.Shield)),
                ("alive_spider", alive.Count(e => e.Kind == EnemyKind.Spider)),
                ("alive_bomber", alive.Count(e => e.Kind == EnemyKind.Bomber)),
                ("alive_healer", alive.Count(e => e.Kind == EnemyKind.Healer)),
                ("alive_charger", alive.Count(e => e.Kind == EnemyKind.Charger)),
                ("alive_splitter", alive.Count(e => e.Kind == EnemyKind.Splitter)),
                ("alive_assassin", alive.Count(e => e.Kind == EnemyKind.Assassin)),
                ("alive_minion", alive.Count(e => e.IsMinion)),
                ("alive_elite", alive.Count(e => e.IsElite)), // 정예(10-29) - 정예가 있는 방에서 얼마나 죽는지
                ("cause", DeathCause.Key));

            Detail($"[사망 #{_stageDeaths}] {_room.RoomName} ({_attemptTurns}턴){bossInfo} | 데스 패널티 골드 -{_hud.LastDeathGoldPenalty} | {StatLine()}");
            LogDeathMaps();

            if (_bossTrial)
            {
                _run.BossHpAtDeath = bossHp.HasValue && bossMaxHp > 0f ? bossHp.Value / bossMaxHp.Value : -1f;
                _run.BossTurns = _roomTurns;
                EndRun(_room.IsBossRoom ? "보스방 사망" : "보스방 밖에서 사망", false);
                return;
            }

            if (_stageDeaths >= MaxDeathsPerStage)
            {
                EndRun($"스테이지 {_room.Stage}에서 {MaxDeathsPerStage}번 사망 - 넘기 힘든 벽", false);
                return;
            }

            // 죽으면 항상 로비로 - 어차피 방1부터 다시라서, 번 골드를 바로 쓰는 게 이득.
            if (FastDeathLobby)
                LobbyTripInPlace();
            else
                _hud.ChooseDeathLobby();
        }

        /// <summary>사망 → 로비 → Main을 씬 로드 없이 흉내 낸다. 로비에서 하는 일(DoShopping)은 전부 정적 지갑만 건드리고,
        /// Main이 다시 뜰 때 PlayerActor.Initialize가 하는 일은 "스냅샷 + 그 사이 새로 산 영구 보너스 차이 더하기"라서,
        /// 그 차이를 지금 플레이어에 직접 더하고 "계속하기"(방1 재시작)를 고르면 결과가 같다.
        /// 씬 로드 한 번에 약 0.15초라(봇 30판 기준 전체 시간의 90% 이상) 이게 제일 큰 속도 개선이다.</summary>
        private void LobbyTripInPlace()
        {
            RunProgress.ApplyPermanentChange(_player.Stats, DoShopping, heal: false); // 회복은 바로 아래 "계속하기"가 다 채운다

            _hud.ChooseDeathContinue(); // FullHeal + 방1 다시 로드 + 새 시도 시작(BeginAttempt/이벤트 방 다시 뽑기)
            _attemptTurns = 0;
            _lastRoomName = null; // 방1에서 죽었어도 새 방으로 취급(맵 기록/판단 기록 초기화)
        }

        private void OnStageClear()
        {
            var stage = _room.Stage;
            var idx = stage - 1;
            _run.StageDeaths[idx] = _stageDeaths;
            _run.StageTurns[idx] = _stageTurns;
            _run.StageClearLevel[idx] = _player.Levels.Level;

            Ev("stage_clear", ("cleared_stage", stage), ("stage_deaths", _stageDeaths), ("stage_turns", _stageTurns),
                ("boss_turns", _roomTurns));
            Detail($"[보스 격파] 스테이지 {stage,2}: 사망 {_stageDeaths,2}회, {_stageTurns,5}턴, 클리어 시 Lv{_player.Levels.Level}, " +
                $"ATK {_player.Stats.AttackPower:0}, 최대HP {_player.Stats.MaxHealth:0}, 보유골드 {GoldWallet.Gold}");

            if (_stageTest)
            {
                _run.BossTurns = _roomTurns;
                EndRun($"{stage}층 보스 격파", true);
                return;
            }

            if (stage >= StageProgress.MaxStage)
            {
                EndRun("스테이지 10 보스 격파 - 완주!", true);
                return;
            }

            // 로비 씬을 건너뛴다(LoopManager.SkipLobbyAfterStageClear) - 저장은 ConfirmStageClear 안에서, Main 로드는 프레임 끝이라
            // 지금 쇼핑하면 로비를 거칠 때와 순서가 같다(저장 → 쇼핑 → 새 Main이 지갑을 읽음).
            _hud.ConfirmStageClear(); // → LoopManager가 저장 후 GameBootstrap.RebuildInPlace(씬 로드 없이 다음 프레임에 다시 짓기)
            _lastScene = null; // 씬 전환과 같은 상태 초기화(다음 Update)
            DoShopping();
            var prefs = CapturePrefs();
            _entrySnapshots.Add((_run.Index, StageProgress.CurrentStage, prefs));
            Ev("stage_enter", ("prefs", prefs));
        }

        /// <summary>1) 보스 예고 칸 위에 서 있으면 안전한 옆 칸으로 피한다 2) 인접한 적이 있으면 체력이 제일 낮은 적을
        /// 때린다 3) 이벤트 칸이 있으면 밟으러 간다(EventGiveUpTurns 안에서만) 4) 없으면 BFS로 "적 옆 칸"까지 최단 경로의 첫 걸음
        /// (예고 칸은 밟지 않음). 경로가 없으면 아무 빈 칸으로.</summary>
        /// <summary>스킬 사용 규칙(단순하게): 1) 예고 칸 위인데 한 칸 이동으로 안전한 칸이 없으면 대시로 탈출
        /// 2) 주변 8칸에 몹 2마리 이상이면 회전 베기 3) 붙어 있는 몹이 없고 대시 경로 끝에 몹이 있으면(착지 칸이 안전할 때) 대시로 붙어서 한 대.
        /// 썼으면 true(이번 턴 행동 끝).</summary>
        /// <summary>9층 리치 회피 낙인 3개 - 다음 예고 공격은 일부러 맞아야 한다(또 피하면 즉사, 맞으면 피해 없이 초기화).</summary>
        private bool LichMustTakeHit => _room.Stage == 9 && _room.IsBossRoom && _room.LichDodgeStacks >= RoomController.LichForceHitStacks
            && _room.Enemies.Any(e => e != null && e.IsBoss && e.PendingBossPattern is BossPatternType.Checker or BossPatternType.SoulOrbs); // 낙인을 푸는 두 패턴만

        private bool TryUseSkill()
        {
            if (LichMustTakeHit)
                return false; // 대시로 예고 칸을 빠져나가지 않게
            var map = _room.Map;
            var start = _player.GridPos;
            var danger = _room.BotDangerTiles; // 일반 궁수 화살 줄은 빠져 있다 - 맞으면서 다가가고, 대시가 되면 아래 대시 공격으로 붙는다

            if (danger.Contains(start))
            {
                var canStepOut =Directions.Any(d => map.IsWalkable(start + d) && !danger.Contains(start + d));
                if (canStepOut || _player.DashCooldown > 0)
                    return false; // 평소처럼 한 칸 회피(ChooseDirection)
                // 피하는 방향은 주문·자세를 잡는 몹(없으면 가장 가까운 몹) 쪽 착지부터 - 아무 쪽으로나 피하면 멀리 있는 정예 주문술사(5턴)에게
                // 다가가다 뒤로 피하기를 끝없이 되풀이했다(10-29 봇 100판 중 83판 턴 제한)
                var aim = _room.Enemies.Where(e => e != null && !e.Stats.IsDead).OrderByDescending(e => e.IsChanting)
                    .ThenBy(e => Mathf.Abs(e.GridPos.x - start.x) + Mathf.Abs(e.GridPos.y - start.y)).FirstOrDefault();
                int AimDistance(Vector2Int d) => aim == null || !_player.PreviewDash(d, out var l, out _) ? 0
                    : Mathf.Abs(aim.GridPos.x - l.x) + Mathf.Abs(aim.GridPos.y - l.y);
                foreach (var d in Directions.OrderBy(AimDistance))
                {
                    if (_player.PreviewDash(d, out var landing, out _) && landing != start && !danger.Contains(landing) && _player.BotDash(d))
                    {
                        _run.DashDodges++;
                        _lastDecision = "대시 회피";
                        return true;
                    }
                }
                return false;
            }

            if (_player.SpinCooldown == 0 && _player.CountSpinTargets() >= 2 && !_player.SpinHitsGuard() && _player.BotSpin())
            {
                _run.Spins++;
                _lastDecision = "회전 베기";
                return true;
            }

            // 1층 멧돼지 기둥 단계엔 대시로 뛰어들지 않는다(기둥 뒤에서 돌진을 기다리는 중 - TryBoarLure)
            var luringBoar = (_room.Stage == 1 && _room.BoarPillarCount > 0) || (_room.GimmickStage >= 6 && _room.GimmickStage <= 9 && _room.BossInvulnerable);
            // 6층 보스방은 대시를 아껴 둔다 - 포위 폭발(5x5)은 대시로만 피한다(10-15). 공격에 써 버리면 보스가 포위 폭발 대신 저격을 써서
            // 봇 측정에서 새 패턴을 거의 안 만나게 된다(사람도 대시를 아껴 두는 게 정석).
            var reserveDashForEncircle = _room.Stage == 6 && _room.Enemies.Any(e => e != null && e.IsBoss && !e.Stats.IsDead);
            if (!luringBoar && !reserveDashForEncircle && _player.DashCooldown == 0 && !Directions.Any(d => map.GetActorAt(start + d) is EnemyActor))
            {
                foreach (var d in Directions)
                {
                    if (_player.PreviewDash(d, out var landing, out var hit) && hit != null && landing != start &&
                        !danger.Contains(landing) && !hit.IsShieldFront(landing) && !hit.IsGuarding && _player.BotDash(d))
                    {
                        _run.DashStrikes++;
                        _lastDecision = "대시 공격";
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>아이템 사용 규칙(단순하게). 횃불(시야는 봇에게 의미 없음)과 반사 부적(봇은 예고 칸을 항상 피해서 쓸 일이 없음)은 안 쓴다.
        /// 썼으면 true.</summary>
        private bool TryUseItemBot()
        {
            var map = _room.Map;
            var start = _player.GridPos;
            var danger = _room.BotDangerTiles;
            var hpRate = _player.Stats.CurrentHealth / Mathf.Max(1f, _player.Stats.MaxHealth);
            var boss = _room.Enemies.FirstOrDefault(e => e != null && e.IsBoss && !e.Stats.IsDead);
            var adjacent = Directions.Count(d => map.GetActorAt(start + d) is EnemyActor);
            var near = _room.EnemiesWithin(start, 3).Count;

            bool Use(ItemType type, Vector2Int? dir, string why)
            {
                if (!Inventory.Has(type) || !_player.BotUseItem(type, dir))
                    return false;
                _lastDecision = $"아이템:{ItemInfo.Name(type)}({why})";
                return true;
            }

            if (_player.RootedTurns > 0 && danger.Contains(start) && Use(ItemType.Cleanse, null, "묶인 채 예고 칸"))
                return true;
            // 주문술사 폭발(즉사급) 예고 칸 안인데 걸어서도 대시로도 못 빠지면 보호막으로 막는다
            if (!_player.Stats.BlockNextHit && _room.Enemies.Any(e => e != null && e.CasterBlastCovers(start))
                && !Directions.Any(d => map.IsWalkable(start + d) && !danger.Contains(start + d)) && _player.DashCooldown > 0
                && Use(ItemType.Barrier, null, "주문 폭발"))
                return true;
            if (boss != null && !_player.Stats.BlockNextHit && Use(ItemType.Barrier, null, "보스전"))
                return true;
            if (boss != null && danger.Count > 0 && hpRate < 0.5f && Use(ItemType.Flash, null, "보스 예고+체력 낮음"))
                return true;
            if (boss != null && GridMap.FootprintDistance(boss, start) == 1 && Use(ItemType.Weakness, null, "보스 옆"))
                return true;
            if (boss == null && near >= 4 && Use(ItemType.Weakness, null, "몹 4+"))
                return true;
            // 보스 예고가 깔린 채 연막을 치면 보스가 예고만 띄우고 멈춰서 사방이 예고 칸이면 영영 못 움직였다(10-19 봇 120판 10층 2400턴 대기)
            if (hpRate < 0.3f && near >= 2 && (boss == null || danger.Count == 0) && Use(ItemType.Smoke, null, "체력 낮음"))
                return true;

            if (Inventory.Has(ItemType.Decoy) && (adjacent >= 3 || (hpRate < 0.35f && adjacent >= 2)))
            {
                foreach (var d in Directions)
                    if (_room.CanPlaceAt(start + d) && Use(ItemType.Decoy, d, "포위"))
                        return true;
            }

            if (Inventory.Has(ItemType.Bomb))
            {
                foreach (var d in Directions)
                {
                    if (!_player.PreviewBomb(d, out var target))
                        continue;
                    var hits = _room.EnemiesWithin(target, 1);
                    if ((hits.Count >= 3 || hits.Any(e => e.IsBoss)) && Use(ItemType.Bomb, d, $"{hits.Count}마리"))
                        return true;
                }
            }

            if (boss != null && Inventory.Has(ItemType.Trap))
            {
                var diff = boss.GridPos - start;
                if (GridMap.FootprintDistance(boss, start) >= 3) // 몸 가장자리까지 3칸 이상
                {
                    var d = Mathf.Abs(diff.x) >= Mathf.Abs(diff.y) ? new Vector2Int(System.Math.Sign(diff.x), 0) : new Vector2Int(0, System.Math.Sign(diff.y));
                    if (_room.CanPlaceAt(start + d) && Use(ItemType.Trap, d, "보스 길목"))
                        return true;
                }
            }
            // 유물 테스트 - 일반 방에서도 다가오는 몹 길목에 덫(사냥꾼의 올가미가 발동할 상황). 6층 보스(망령 궁수)는 거의 안 움직여서 보스 덫만으론 안 걸렸다.
            if (_relicTest && boss == null && Inventory.Has(ItemType.Trap))
            {
                foreach (var e in _room.Enemies.Where(e => e != null && !e.Stats.IsDead && !e.IsLarge && e.Kind != EnemyKind.Ranged)
                             .OrderBy(e => GridMap.FootprintDistance(e, start)))
                {
                    var dist = GridMap.FootprintDistance(e, start);
                    if (dist < 2 || dist > 4)
                        continue;
                    var diff = e.GridPos - start;
                    var d = Mathf.Abs(diff.x) >= Mathf.Abs(diff.y) ? new Vector2Int(System.Math.Sign(diff.x), 0) : new Vector2Int(0, System.Math.Sign(diff.y));
                    if (_room.CanPlaceAt(start + d) && Use(ItemType.Trap, d, "몹 길목(유물 테스트)"))
                        return true;
                    break;
                }
            }
            return false;
        }

        /// <summary>속박 중 행동 - 붙은 몹 중 방패 정면이 아닌 쪽 우선, 체력 낮은 순으로 공격. 없으면 대기.</summary>
        private void ActWhileRooted()
        {
            var map = _room.Map;
            var start = _player.GridPos;
            var best = Directions
                .Select(d => (Dir: d, Enemy: map.GetActorAt(start + d) as EnemyActor))
                .Where(t => t.Enemy != null && !t.Enemy.Stats.IsDead && !t.Enemy.IsGuarding) // 반격 자세면 묶인 채 기다린다
                .OrderBy(t => t.Enemy.IsShieldFront(start) ? 1 : 0)
                .ThenBy(t => t.Enemy.Stats.CurrentHealth)
                .FirstOrDefault();
            if (best.Enemy != null)
            {
                _lastDecision = "속박-공격";
                _player.BotAct(best.Dir);
                return;
            }
            _lastDecision = "속박-대기";
            _player.BotWait();
            _run.Waits++;
        }

        private Vector2Int? ChooseDirection()
        {
            var map = _room.Map;
            var start = _player.GridPos;
            var danger = _room.BotDangerTiles;

            if (LichMustTakeHit && danger.Count > 0)
            {
                // 회피 낙인 3개 - 예고 칸에 서 있으면 그대로 맞고, 아니면 가장 가까운 예고 칸으로
                if (danger.Contains(start))
                {
                    _lastDecision = "낙인 - 맞기 대기";
                    return null;
                }
                var toHit = FirstStepTo(c => danger.Contains(c), c => map.IsWalkable(c));
                if (toHit.HasValue)
                {
                    _lastDecision = "낙인 - 맞으러";
                    return toHit.Value;
                }
            }

            if (danger.Contains(start))
            {
                Vector2Int? safest = null;
                var fewestAdjacent = int.MaxValue;
                // 11-02 궁수 겨눔은 옆으로(궁수와 대각선 쪽으로) 피한다 - 뒤로 물러나면 다시 궁수 줄 위라서
                // 걸어 들어감 → 겨눔 → 뒤로 회피를 끝없이 되풀이했다. 몹 인접(×2)이 더 중요하고, 궁수 줄은 동점일 때만 가른다.
                var aimArchers = _room.Enemies.Where(e => e != null && !e.Stats.IsDead && e.Kind == EnemyKind.Ranged).ToList();
                foreach (var d in Directions)
                {
                    var next = start + d;
                    if (!map.IsWalkable(next) || danger.Contains(next))
                        continue;
                    var onArcherLine = aimArchers.Any(a => ArcherCanShoot(map, a.GridPos, next, EnemyActor.RangedAttackRange + 1));
                    var adjacentEnemies = 2 * (Directions.Count(dd => map.GetActorAt(next + dd) is EnemyActor)
                                          + (_room.IsSlimePuddle(next) ? 2 : 0)) // 4층 점액 - 밟으면 한 턴 묶인다
                                          + (onArcherLine ? 1 : 0);
                    if (adjacentEnemies < fewestAdjacent)
                    {
                        fewestAdjacent = adjacentEnemies;
                        safest = d;
                    }
                }
                if (safest.HasValue)
                {
                    _run.Dodges++;
                    _lastDecision = "회피";
                    return safest.Value;
                }
                // 둘레가 전부 예고 칸(정예 3x3 한가운데) - 두 칸 걸어 빠질 수 있는 쪽으로 한 칸(10-29 정예 예고를 2턴 전으로 당기면서)
                foreach (var d in Directions)
                {
                    var next = start + d;
                    if (map.IsWalkable(next) && Directions.Any(dd => map.IsWalkable(next + dd) && !danger.Contains(next + dd)))
                    {
                        _run.Dodges++;
                        _lastDecision = "회피(두 칸)";
                        return d;
                    }
                }
            }

            if (TryHandleGolemCrystals(map, danger, out var crystalStep))
                return crystalStep;
            if (TryStageGimmick(map, danger, out var gimmickStep))
                return gimmickStep;
            if (TryFillOgreHole(map, danger, out var fill))
                return fill;
            if (TryBoarLure(map, danger, out var lure))
                return lure;

            // 방패병: 정면(피해 20%)은 피하고 옆/뒤로 돌아 들어간다. 붙어 있는 동안 방패병은 못 돌기 때문에 옆에 붙기만 하면 된다.
            // 적 체력이 CrossfireGiveUpTurns턴 동안 안 줄면(돌아갈 자리가 없는 좁은 방 등) 그냥 정면을 때린다.
            var giveUpFlank = _turnsSinceProgress >= CrossfireGiveUpTurns;
            Func<Vector2Int, bool> walkableSafe = c => map.IsWalkable(c) && !danger.Contains(c) && !_room.IsSlimePuddle(c);

            // "몹 옆 칸" 목표 집합을 몹 쪽에서 한 번만 만든다 - 예전엔 BFS가 칸을 꺼낼 때마다 LINQ로 이웃 4칸을 봐서
            // 18x18 방에서 봇 판단 시간의 대부분을 먹었다(결과와 탐색 순서는 같음).
            var adjacentAny = AdjacentAnyBuffer;
            var adjacentFlank = AdjacentFlankBuffer;
            adjacentAny.Clear();
            adjacentFlank.Clear();
            foreach (var e in _room.Enemies)
            {
                if (e == null || !ReferenceEquals(map.GetActorAt(e.GridPos), e) || e.IsBladeProof)
                    continue; // 분신·거울상 옆은 공격 목표 자리가 아니다
                if (e.IsLarge)
                {
                    // 3x3 보스 - 몸 둘레에 상하좌우로 붙는 칸 전부(몸 안 칸은 목표가 아님)
                    foreach (var cell in GridMap.CellsOf(e))
                    foreach (var d in Directions)
                    {
                        var c = cell + d;
                        if (GridMap.Occupies(e, c))
                            continue;
                        adjacentAny.Add(c);
                        adjacentFlank.Add(c);
                    }
                    continue;
                }
                foreach (var d in Directions)
                {
                    var c = e.GridPos + d;
                    adjacentAny.Add(c);
                    if (!e.IsShieldFront(c))
                        adjacentFlank.Add(c);
                }
            }

            EnemyActor target = null;
            var targetDir = Vector2Int.zero;
            var targetFront = false;
            foreach (var d in Directions)
            {
                if (!(map.GetActorAt(start + d) is EnemyActor e) || e.Stats.IsDead || e.IsBladeProof || e.IsGuarding)
                    continue; // 칼이 안 통하는 분신·거울상은 때려 봐야 턴만 버린다, 반격 자세인 반격병은 되받아친다
                // 우선순위: 방패 정면이 아닌 몹 > 주문술사(두면 즉사급 폭발) > 치유사(살려두면 다른 몹을 고친다) > 체력 낮은 몹
                var front = e.IsShieldFront(start);
                bool better;
                if (target == null)
                    better = true;
                else if (front != targetFront)
                    better = targetFront;
                else if ((e.Kind == EnemyKind.Caster) != (target.Kind == EnemyKind.Caster))
                    better = e.Kind == EnemyKind.Caster;
                else if ((e.Kind == EnemyKind.Healer) != (target.Kind == EnemyKind.Healer))
                    better = e.Kind == EnemyKind.Healer;
                else
                    better = e.Stats.CurrentHealth < target.Stats.CurrentHealth;
                if (better)
                {
                    target = e;
                    targetDir = d;
                    targetFront = front;
                }
            }
            if (target != null && targetFront && !giveUpFlank)
            {
                var flank = FirstStepTo(adjacentFlank.Contains, walkableSafe);
                if (flank.HasValue)
                {
                    _run.ShieldFlanks++;
                    _lastDecision = "방패 옆으로";
                    return flank.Value;
                }
            }
            if (target != null)
            {
                _lastDecision = targetFront ? "공격(방패 정면)" : "공격";
                return targetDir;
            }
            // 붙은 몹이 전부 반격 자세인 반격병이면 한 턴 기다린다(다음 몹 턴에 자세를 풀고 때리러 온다). 진척 없이 오래 끌리면 그만 기다린다.
            if (_turnsSinceProgress < CrossfireGiveUpTurns
                && Directions.Any(d => map.GetActorAt(start + d) is EnemyActor g && !g.Stats.IsDead && g.IsGuarding))
            {
                _lastDecision = "반격 자세 대기";
                return null;
            }
            // 주문을 외우는 주문술사가 있으면 그쪽부터 잡으러 간다
            var caster = _turnsSinceProgress < CrossfireGiveUpTurns ? _room.Enemies.FirstOrDefault(e => e != null && e.IsChanting) : null;
            if (caster != null) // 길이 막혀 오래 못 닿으면(봇 100판: 갇힌 주문술사 앞에서 왔다 갔다) 평소 목표로
            {
                var toCaster = FirstStepTo(c => c != caster.GridPos && Directions.Any(d => c + d == caster.GridPos), walkableSafe);
                if (toCaster.HasValue)
                {
                    _lastDecision = "주문술사로";
                    return toCaster.Value;
                }
            }

            // 이벤트 칸 - 옆에 적이 없을 때만, 그리고 이 방에서 EventGiveUpTurns턴 안에 못 밟으면 포기
            // (몹이 길을 막았다 비켰다 하면 이벤트만 쫓다가 영원히 왔다 갔다 하던 문제).
            if (_room.Event != null && _roomTurns < EventGiveUpTurns)
            {
                var eventPos = _room.Event.GridPos;
                var step = FirstStepTo(c => c == eventPos, c => c == eventPos || (map.IsWalkable(c) && !danger.Contains(c)));
                if (step.HasValue)
                {
                    _lastDecision = "이벤트로";
                    return step.Value;
                }
                _lastDecision = "이벤트경로없음";
            }

            // 적에게 가는 길에 이벤트 칸이 있으면 그냥 밟고 지나간다.
            var eventCell = _room.Event != null ? _room.Event.GridPos : (Vector2Int?)null;
            Func<Vector2Int, bool> isEnemyAdjacentAny = adjacentAny.Contains;
            Func<Vector2Int, bool> isEnemyAdjacent = giveUpFlank ? isEnemyAdjacentAny : adjacentFlank.Contains;
            Func<Vector2Int, bool> passable = c => (map.IsWalkable(c) || c == eventCell) && !danger.Contains(c) && !_room.IsSlimePuddle(c);

            // 궁수가 2마리 이상 살아 있으면 "여러 궁수가 동시에 쏠 수 있는 칸"을 비싸게 쳐서 돌아간다(한 줄로 선 궁수
            // 둘을 정면으로 걸어가다 3턴 연속 두 발씩 맞고 죽던 문제 - 7층/10층 일반 방 사망의 대부분). 궁수 1마리가
            // 쏘는 칸은 추가 비용 없음 - 1:1이면 맞더라도 그냥 다가가서 때린다(안 그러면 도망 다니는 궁수를 못 잡고 턴 제한에 걸린다).
            // 비용이지 금지가 아니라서 돌아갈 길이 없으면 맞으면서라도 간다.
            // 단, 두 경우엔 우회를 포기하고 맞으면서 돌진한다(100판 테스트에서 붙어 다니는 궁수 둘 앞에서 매 턴 경로가 바뀌어
            // 제자리 왕복하다 93판이 턴 제한에 걸렸다): 1) 궁수들이 한 턴에 주는 피해로 CrossfireDangerTurns턴을 맞아도 안 죽을
            // 만큼 체력이 넉넉할 때 2) 적 체력이 CrossfireGiveUpTurns턴 동안 전혀 안 줄었을 때(진행이 막힘).
            var archers = _room.Enemies.Where(e => e != null && !e.Stats.IsDead && (e.Kind == EnemyKind.Ranged || (e.Kind == EnemyKind.Spider && e.IsElite))).ToList(); // 정예 거미도 원거리(10-29)
            var archerVolley = archers.Select(a => a.Stats.AttackPower).OrderByDescending(a => a).Take(2).Sum();
            var crossfireDangerous = _player.Stats.CurrentHealth < archerVolley * CrossfireDangerTurns;
            Vector2Int? toEnemy = null;
            if (archers.Count >= 2 && crossfireDangerous && _turnsSinceProgress < CrossfireGiveUpTurns)
            {
                toEnemy = CheapestFirstStepTo(isEnemyAdjacent, passable, c =>
                {
                    var shooters = archers.Count(a => ArcherCanShoot(map, a.GridPos, c));
                    return shooters >= 2 ? CrossfireStepCost * shooters : 0;
                });
                if (toEnemy.HasValue)
                {
                    _lastDecision = "적에게(십자포화 고려)";
                    if (toEnemy != FirstStepTo(isEnemyAdjacent, passable))
                    {
                        _run.CrossfireDetours++;
                        _lastDecision = "적에게(십자포화 우회)";
                    }
                }
            }
            if (!toEnemy.HasValue && archers.Count > 0)
            {
                // 11-02 궁수 겨누기 뒤(사용자): 궁수 사격 줄을 피해 대각선으로 다가가다가, 궁수가 줄을 맞춰 오면 대시 거리 안에서
                // 대시로 붙는다(대시 공격은 TryUseSkill이 먼저 처리 - 같은 줄, 대시 거리 안, 착지 칸이 예고 칸이 아닐 때).
                // 매 걸음 "적까지 거리가 실제로 줄어드는 칸"만 고르고, 그중 궁수가 쏠 수 있는 칸이 아닌 쪽을 먼저 고른다.
                // 거리가 안 줄면 안 움직이므로 옆걸음 왕복이 없다(경로 비용 방식은 4칸 궁수가 옆으로 따라와서 제자리 왕복했다).
                toEnemy = ArcherAwareStep(isEnemyAdjacent, passable, c => archers.Any(a => ArcherCanShoot(map, a.GridPos, c)));
                if (toEnemy.HasValue)
                    _lastDecision = "적에게(궁수 대각선)";
            }
            if (!toEnemy.HasValue)
            {
                toEnemy = FirstStepTo(isEnemyAdjacent, passable);
                _lastDecision = "적에게";
            }
            if (!toEnemy.HasValue && !giveUpFlank)
            {
                toEnemy = FirstStepTo(isEnemyAdjacentAny, passable); // 방패 옆자리가 다 막혔으면 정면이라도
                _lastDecision = "적에게(방패 정면)";
            }
            if (!toEnemy.HasValue && NpcPending)
            {
                // 방을 비운 뒤 나타난 NPC - 주변 8칸(말을 걸 수 있는 자리)까지 걸어간다. 출구는 밟으면 바로 넘어가니 피해서.
                var npcPos = _room.Npc.GridPos;
                var exitCell = _room.ExitPosition;
                toEnemy = FirstStepTo(c => c != npcPos && Mathf.Abs(c.x - npcPos.x) <= 1 && Mathf.Abs(c.y - npcPos.y) <= 1,
                    c => passable(c) && c != exitCell);
                _lastDecision = "NPC에게";
                if (!toEnemy.HasValue)
                    _npcHandled = _room.Npc; // 갈 길이 없으면 포기
            }
            if (!toEnemy.HasValue && _room.ExitPosition.HasValue)
            {
                // 몹을 다 잡으면 출구 칸이 열린다 - 그 칸까지 걸어간다(이벤트는 위에서 먼저 챙겼다).
                var exit = _room.ExitPosition.Value;
                toEnemy = FirstStepTo(c => c == exit, passable);
                _lastDecision = "출구로";
            }
            if (toEnemy.HasValue)
                return toEnemy.Value;

            // 예고 칸이 유일한 길을 오래 막고 있으면(봇 100판: 연막에 멈춘 돌진병의 예고 줄이 통로를 3000턴 막음) 예고 칸도 지나간다 -
            // 연막 속 몹은 움직이지 않아 그 예고는 지금 터지지 않는다.
            if (_turnsSinceProgress >= CrossfireGiveUpTurns && _player.InSmoke)
            {
                var through = FirstStepTo(isEnemyAdjacentAny, c => map.IsWalkable(c) && !_room.IsSlimePuddle(c));
                if (through.HasValue)
                {
                    _lastDecision = "연막 속 예고 칸 통과";
                    return through.Value;
                }
            }

            // 갈 길이 없으면 예고 칸이 아닌 아무 빈 칸으로, 그것도 없으면 대기.
            foreach (var d in Directions)
            {
                if (map.IsWalkable(start + d) && !danger.Contains(start + d))
                {
                    _lastDecision = "경로없음-아무데나";
                    return d;
                }
            }
            // 사방이 예고 칸인 채 BoxedWaitLimit턴째 그대로면 예고가 멈춘 것(연막 속 보스 등) - 예고 칸이라도 빠져나간다
            _boxedWaits = _boxedTurn == _attemptTurns - 1 ? _boxedWaits + 1 : 1;
            _boxedTurn = _attemptTurns;
            if (_boxedWaits > BoxedWaitLimit)
                foreach (var d in Directions)
                    if (map.IsWalkable(start + d))
                    {
                        _boxedWaits = 0;
                        _lastDecision = "예고 멈춤-빠져나감";
                        return d;
                    }
            _lastDecision = "대기";
            return null;
        }

        private const int BoxedWaitLimit = 4;
        private int _boxedWaits, _boxedTurn = -10;

        // 4층 점액 줄 대기 - 기다려도 씻기지 않는 줄은 그 방에서 뺀다(TryStageGimmick)
        private const int SlimeLineWaitLimit = 12;
        private (Vector2Int, int)? _slimeWaitLine;
        private int _slimeWaitTurns, _slimeWaitPuddles;
        private readonly HashSet<(Vector2Int, int)> _slimeBadLines = new HashSet<(Vector2Int, int)>();

        private static readonly HashSet<Vector2Int> LureSpotsBuffer = new HashSet<Vector2Int>();

        /// <summary>3층 골렘 수정 폭탄 - 붙어 있으면 깬다. 가장 급한 수정을 제때(걸음 + 깨는 1턴 <= 남은 턴) 깰 수 있으면 깨러 가고,
        /// 못 깨면서 폭발 예고 칸 위면 예고 밖(바위 뒤)으로 피한다. 급하지 않으면 가까운 수정부터 깨러 간다. 처리했으면 true.</summary>
        private bool TryHandleGolemCrystals(GridMap map, IReadOnlyCollection<Vector2Int> danger, out Vector2Int? dir)
        {
            dir = null;
            var fuse = _room.GolemCrystalFuse;
            if (fuse.Count == 0)
                return false;
            var start = _player.GridPos;
            foreach (var d in Directions)
            {
                if (fuse.ContainsKey(start + d))
                {
                    _lastDecision = "수정 깨기";
                    dir = d;
                    return true;
                }
            }

            // 플레이어에서 각 칸까지 걸음 수(BFS)
            var dist = new Dictionary<Vector2Int, int> { [start] = 0 };
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                foreach (var d in Directions)
                {
                    var n = c + d;
                    if (dist.ContainsKey(n) || !map.IsWalkable(n))
                        continue;
                    dist[n] = dist[c] + 1;
                    queue.Enqueue(n);
                }
            }
            int StepsTo(Vector2Int crystal)
            {
                var best = int.MaxValue;
                foreach (var d in Directions)
                    if (dist.TryGetValue(crystal + d, out var s) && s < best)
                        best = s;
                return best;
            }

            Vector2Int? target = null;
            var targetLeft = int.MaxValue;
            foreach (var pair in fuse)
            {
                var steps = StepsTo(pair.Key);
                if (steps == int.MaxValue || steps + 1 > pair.Value)
                    continue; // 제때 못 깬다
                if (pair.Value < targetLeft || (pair.Value == targetLeft && steps < StepsTo(target.Value)))
                {
                    target = pair.Key;
                    targetLeft = pair.Value;
                }
            }
            var mostUrgent = fuse.Values.Min();
            var urgentUnreachable = fuse.Any(p => p.Value == mostUrgent && (StepsTo(p.Key) + 1 > p.Value));
            if (urgentUnreachable && danger.Contains(start))
            {
                var hide = FirstStepTo(c => !danger.Contains(c), map.IsWalkable);
                if (hide.HasValue)
                {
                    _lastDecision = "바위 뒤로";
                    dir = hide;
                    return true;
                }
            }
            if (!target.HasValue)
                return false;
            var goal = target.Value;
            var step = FirstStepTo(c => Directions.Any(d => c + d == goal), map.IsWalkable);
            if (!step.HasValue)
                return false;
            _lastDecision = "수정으로";
            dir = step;
            return true;
        }

        /// <summary>2층 오우거 바닥 구멍 - 4개 이상 쌓였거나 붙어 있는 적이 없으면 가까운 구멍을 메우러 간다(붙어서 그쪽으로 움직이면 메움).
        /// 처리했으면 true.</summary>
        private bool TryFillOgreHole(GridMap map, IReadOnlyCollection<Vector2Int> danger, out Vector2Int? dir)
        {
            dir = null;
            var holes = _room.OgreHoles;
            if (holes.Count == 0)
                return false;
            var start = _player.GridPos;
            var engaged = Directions.Any(d => map.GetActorAt(start + d) is EnemyActor);
            if (holes.Count < 4 && engaged)
                return false; // 급하지 않으면 붙은 적부터
            foreach (var d in Directions)
            {
                if (holes.Contains(start + d))
                {
                    _lastDecision = "구멍 메우기";
                    dir = d;
                    return true;
                }
            }
            var step = FirstStepTo(c => Directions.Any(d => holes.Contains(c + d)), c => map.IsWalkable(c) && !danger.Contains(c));
            if (!step.HasValue)
                return false;
            _lastDecision = "구멍으로";
            dir = step;
            return true;
        }

        /// <summary>1층 멧돼지 기둥 단계 - 기둥이 서 있는 동안 멧돼지는 받는 피해 90% 감소라 때려 봐야 소용없다. 멧돼지 몸 폭 안에서 같은 줄에 있는
        /// 기둥 바로 뒤(1~2칸)에 서서 돌진이 기둥에 박히게 유도한다(돌진 방향 = 예고 때 플레이어 쪽 주축, 기둥은 벽이라 예고도 기둥 앞에서 끊김).
        /// 10-14 측정: 정면으로 때리다 1층 보스방 사망 12회(목표 3) - 사람은 패턴을 보고 하는 걸 봇도 하게.
        /// 처리했으면 true(dir == null이면 그 자리에서 대기).</summary>
        private bool TryBoarLure(GridMap map, IReadOnlyCollection<Vector2Int> danger, out Vector2Int? dir)
        {
            dir = null;
            if (_room.Stage == 1 && _room.BoarPillarCount > 0)
                return LureBehind(map, danger, _room.BoarPillars, "기둥", out dir);
            if (_room.CrushActive)
                return TryCrusherLure(map, danger, out dir); // 8층 조여 오는 벽 - 가장 많이 들어온 벽을 등지고 도끼 충격파를 그쪽으로
            return false;
        }

        /// <summary>8층 조여 오는 벽 - 가장 많이 들어온 벽(같으면 남은 넓이가 좁은 축)의 바로 안쪽 줄에 서되, 미노타우로스에서 그 벽 쪽이 주축이
        /// 되는 자리(도끼 충격파가 내 쪽 = 그 벽 쪽으로 뻗게). 보스 바로 옆은 피한다. 아직 한 줄도 안 들어왔으면 평소처럼 싸운다.</summary>
        private bool TryCrusherLure(GridMap map, IReadOnlyCollection<Vector2Int> danger, out Vector2Int? dir)
        {
            dir = null;
            var inset = _room.CrushInset;
            var boss = _room.Enemies.FirstOrDefault(e => e != null && e.IsBoss && !e.Stats.IsDead);
            if (boss == null || inset.Max() == 0)
                return false;
            var side = Enumerable.Range(0, 4).OrderByDescending(s => inset[s])
                .ThenBy(s => s < 2 ? _room.CrushInnerWidth : _room.CrushInnerHeight).First();
            // 그 벽 바로 안쪽 줄
            int line = side switch { 0 => inset[0], 1 => map.Width - 1 - inset[1], 2 => inset[2], _ => map.Height - 1 - inset[3] };
            bool OnLine(Vector2Int c) => side < 2 ? c.x == line : c.y == line;
            bool Spot(Vector2Int c)
            {
                if (!OnLine(c) || GridMap.FootprintDistance(boss, c) <= 1)
                    return false;
                var d = c - boss.GridPos;
                return side < 2 ? Mathf.Abs(d.x) >= Mathf.Abs(d.y) : Mathf.Abs(d.y) > Mathf.Abs(d.x); // 그 벽 쪽이 주축
            }
            var start = _player.GridPos;
            if (Spot(start))
            {
                _lastDecision = "조여 오는 벽 등지고 대기";
                return true;
            }
            var step = FirstStepTo(Spot, c => map.IsWalkable(c) && !danger.Contains(c));
            if (!step.HasValue)
                return false;
            _lastDecision = "조여 오는 벽 쪽으로";
            dir = step;
            return true;
        }

        /// <summary>보스 몸 폭 안 같은 줄에 있는 장애물 바로 뒤(1~2칸)에 서서 보스의 돌진·줄 공격이 장애물에 걸리게 한다(1층 기둥).</summary>
        // 유도하며 기다리는데 장애물 수가 오래 안 바뀌면(보스가 갇혀 못 오는 등) 잠깐 싸우러 간다
        private int _lureIdleTurns, _lureLastCount = -1, _lureBreakTurns;
        private const int LureIdleLimit = 30, LureBreakLength = 10;

        private bool LureBehind(GridMap map, IReadOnlyCollection<Vector2Int> danger, IEnumerable<Vector2Int> obstacles, string what, out Vector2Int? dir)
        {
            dir = null;
            var count = obstacles.Count();
            if (count != _lureLastCount)
            {
                _lureLastCount = count;
                _lureIdleTurns = 0;
                _lureBreakTurns = 0;
            }
            if (_lureBreakTurns > 0)
            {
                _lureBreakTurns--;
                return false; // 잠깐 평소처럼 싸운다
            }
            if (++_lureIdleTurns > LureIdleLimit)
            {
                _lureIdleTurns = 0;
                _lureBreakTurns = LureBreakLength;
                return false;
            }
            EnemyActor boar = null;
            foreach (var e in _room.Enemies)
                if (e != null && e.IsBoss && !e.Stats.IsDead)
                    boar = e;
            if (boar == null)
                return false;

            var center = boar.GridPos;
            var r = boar.FootprintRadius;
            var spots = LureSpotsBuffer;
            spots.Clear();
            foreach (var p in obstacles)
            foreach (var d in Directions)
            {
                var rel = p - center;
                var along = rel.x * d.x + rel.y * d.y;
                var side = d.x != 0 ? rel.y : rel.x;
                if (along < r + 1 || Mathf.Abs(side) > r)
                    continue; // 기둥이 몸 앞쪽(그 방향)에 있고 몸 폭 안이어야 돌진 경로에 걸린다
                for (var k = 1; k <= 2; k++)
                {
                    var t = p + d * k;
                    if ((t == _player.GridPos || map.IsWalkable(t)) && !danger.Contains(t) && GridMap.FootprintDistance(boar, t) > 1)
                        spots.Add(t);
                }
            }
            var loose = false;
            if (spots.Count == 0)
            {
                // 같은 줄에 걸린 장애물이 없다 - 장애물을 사이에 두고 보스 반대편(줄은 안 맞아도)에 서서 기다리면 보스가 따라오며 줄이 맞는다
                // (10-14 봇: 9층 항아리가 리치와 다른 줄이면 숨을 자리를 못 찾아 무적 리치와 싸우다 판당 29.5번 죽었다)
                loose = true;
                foreach (var p in obstacles)
                foreach (var d in Directions)
                {
                    var rel = p - center;
                    if (rel.x * d.x + rel.y * d.y < r + 1)
                        continue; // 보스에서 봤을 때 장애물이 그 방향 앞쪽
                    for (var k = 1; k <= 2; k++)
                    {
                        var t = p + d * k;
                        if ((t == _player.GridPos || map.IsWalkable(t)) && !danger.Contains(t) && GridMap.FootprintDistance(boar, t) > 1)
                            spots.Add(t);
                    }
                }
                if (spots.Count == 0)
                    return false;
            }
            if (spots.Contains(_player.GridPos))
            {
                _lastDecision = loose ? $"{what} 건너편 대기" : $"{what} 뒤 대기";
                return true;
            }
            var step = FirstStepTo(spots.Contains, c => map.IsWalkable(c) && !danger.Contains(c));
            if (!step.HasValue)
                return false;
            _lastDecision = $"{what} 뒤로";
            dir = step;
            return true;
        }

        /// <summary>4~7층 기믹 - 4 졸개부터 잡기 / 5 감염이면 빛버섯 / 6 촛불 옆에 서서 저격 기다리기 / 7 분신과 대각선 줄에 서서 X자 베기 기다리기.
        /// (8·9층은 TryBoarLure의 장애물 유도.) 처리했으면 true(dir == null이면 그 자리 대기).</summary>
        private bool TryStageGimmick(GridMap map, IReadOnlyCollection<Vector2Int> danger, out Vector2Int? dir)
        {
            dir = null;
            var start = _player.GridPos;
            Func<Vector2Int, bool> passable = c => map.IsWalkable(c) && !danger.Contains(c) && !_room.IsSlimePuddle(c);
            switch (_room.GimmickStage)
            {
                case 4:
                {
                    // 4층 분열 - 점액이 반 넘게 쌓이면 포탑 파동(내 줄 일직선)이 점액을 많이 지나가는 줄로 가서 기다린다.
                    // 포탑은 벽을 따라 내 줄에 맞추고 쏘니, 점액이 가장 많은 줄(포탑 벽과 수직인 줄)에 서 있으면 된다. 킹 바로 옆은 피한다.
                    var puddles = _room.SlimePuddles;
                    var turret = _room.SlimeTurret;
                    if (turret == null || puddles.Count < RoomController.SlimePuddleLimit / 2)
                        return false;
                    var n = _room.SlimeTurretNormal;
                    var king = _room.Enemies.FirstOrDefault(e => e != null && e.IsBoss && !e.Stats.IsDead);
                    int LineKey(Vector2Int c) => n.x != 0 ? c.y : c.x; // 왼쪽·오른쪽 벽 포탑이면 가로줄(y), 위·아래면 세로줄(x)
                    // 포탑이 못 오는 줄(출구 구석 등)에서 기다리면 파동이 그 줄을 영영 안 씻었다(10-19 봇 169판 4층 2600턴 대기) -
                    // 한 줄에서 SlimeLineWaitLimit턴 기다려도 점액이 안 줄면 그 줄(같은 벽 포탑 기준)은 이 방에서 빼고, 남은 줄이 없으면 평소대로 싸운다.
                    var counts = puddles.GroupBy(LineKey).Where(g => !_slimeBadLines.Contains((n, g.Key)))
                        .ToDictionary(g => g.Key, g => g.Count());
                    if (counts.Count == 0)
                        return false;
                    var bestLine = counts.OrderByDescending(kv => kv.Value).First().Key;
                    bool Spot(Vector2Int c) => LineKey(c) == bestLine && (king == null || GridMap.FootprintDistance(king, c) > 1);
                    if (Spot(start))
                    {
                        if (_slimeWaitLine != (n, bestLine) || puddles.Count < _slimeWaitPuddles)
                        {
                            _slimeWaitLine = (n, bestLine);
                            _slimeWaitTurns = 0;
                        }
                        _slimeWaitPuddles = puddles.Count;
                        if (++_slimeWaitTurns > SlimeLineWaitLimit)
                        {
                            _slimeBadLines.Add((n, bestLine));
                            _slimeWaitLine = null;
                            return false;
                        }
                        _lastDecision = "점액 줄에서 파동 대기";
                        return true;
                    }
                    var step = FirstStepTo(Spot, passable);
                    if (!step.HasValue)
                        return false;
                    _lastDecision = "점액 줄로";
                    dir = step;
                    return true;
                }
                case 9:
                {
                    // 9층 죽음의 낙인(10-19) - 리치 둘레 칸 중, 구체들이 그 칸으로 오다가 리치 몸을 먼저 지나가는(흡수되는) 칸에 서서 기다린다.
                    // 구체 길은 게임과 같은 규칙(RoomController.DoomOrbNext)으로 미리 따라가 본다. 나에게 바로 오는 구체는 감점.
                    if (!_room.DoomActive)
                        return false;
                    var orbs = _room.DoomOrbPositions.ToList();
                    var lich = _room.Enemies.FirstOrDefault(e => e != null && e.IsBoss && !e.Stats.IsDead);
                    if (orbs.Count == 0 || lich == null)
                        return false;
                    int Score(Vector2Int t)
                    {
                        var field = _room.DoomField(t);
                        var score = 0;
                        foreach (var o in orbs)
                        {
                            var p = o;
                            for (var k = 0; k < 60 && p != t && !GridMap.Occupies(lich, p); k++)
                            {
                                var next = RoomController.DoomOrbNext(p, t, field);
                                if (next == p)
                                    break;
                                p = next;
                            }
                            score += GridMap.Occupies(lich, p) ? 2 : p == t ? -1 : 0;
                        }
                        return score;
                    }
                    var spots = new Dictionary<Vector2Int, int>();
                    foreach (var c in GridMap.Cells(lich.GridPos, lich.FootprintRadius + 1))
                        if (GridMap.FootprintDistance(lich, c) == 1 && (c == start || passable(c)))
                            spots[c] = Score(c);
                    if (spots.Count == 0)
                        return false;
                    var best = spots.Values.Max();
                    if (best <= 0)
                        return false; // 어디서든 리치를 못 지나온다 - 평소대로(구체는 맞으며 버틴다)
                    if (spots.TryGetValue(start, out var here) && here == best)
                    {
                        _lastDecision = "낙인-구체 유도 대기";
                        return true;
                    }
                    var step = FirstStepTo(c => spots.TryGetValue(c, out var v) && v == best, passable);
                    if (!step.HasValue)
                        return false;
                    _lastDecision = "낙인-구체 유도 자리로";
                    dir = step;
                    return true;
                }
                case 5:
                {
                    // 10-16: 안개 감염이 곧이면(2턴 이하) 맑은 공기(빛버섯 먹은 자리 둘레 3x3)로 들어간다
                    var airs = _room.CleanAirCenters;
                    if (airs.Count > 0 && _room.InfectionClock <= 2 && !_room.InCleanAir(start))
                    {
                        var toAir = FirstStepTo(c => _room.InCleanAir(c), passable);
                        if (toAir.HasValue)
                        {
                            _lastDecision = "맑은 공기로";
                            dir = toAir;
                            return true;
                        }
                    }
                    if (_room.Infection == 0 || _room.Mushrooms.Count == 0)
                        return false;
                    var shrooms = _room.Mushrooms;
                    var step = FirstStepTo(c => shrooms.Contains(c), c => shrooms.Contains(c) || passable(c));
                    if (!step.HasValue)
                        return false;
                    _lastDecision = "빛버섯으로";
                    dir = step;
                    return true;
                }
                case 6:
                {
                    if (_room.SoulTargetActive)
                    {
                        // 영혼 과녁(10-23) - 저격(X자·마름모)은 내 자리 둘레 한 칸을 덮으니, 과녁에서 2칸 넘게 떨어진 칸에 선다
                        var targets = _room.SoulTargets;
                        bool Safe(Vector2Int c) => targets.All(k => Mathf.Max(Mathf.Abs(k.x - c.x), Mathf.Abs(k.y - c.y)) >= 3);
                        if (targets.Count == 0 || Safe(start))
                            return false;
                        var away = FirstStepTo(Safe, passable);
                        if (!away.HasValue)
                            return false;
                        _lastDecision = "과녁에서 멀리";
                        dir = away;
                        return true;
                    }
                    var candles = _room.Candles;
                    if (candles.Count == 0)
                        return false;
                    bool NextToCandle(Vector2Int c) => !candles.Contains(c) && candles.Any(k => Mathf.Max(Mathf.Abs(k.x - c.x), Mathf.Abs(k.y - c.y)) == 1);
                    if (NextToCandle(start))
                    {
                        _lastDecision = "촛불 옆 대기";
                        return true;
                    }
                    var step = FirstStepTo(NextToCandle, passable);
                    if (!step.HasValue)
                        return false;
                    _lastDecision = "촛불 옆으로";
                    dir = step;
                    return true;
                }
                case 7:
                {
                    if (_room.ShadowBeatSafe is Vector2Int beatSafe)
                    {
                        // 그림자 박자(10-23) - 이번 박자의 빈 칸으로(제자리면 대기)
                        if (start == beatSafe)
                        {
                            _lastDecision = "박자 빈 칸 대기";
                            return true;
                        }
                        var toSafe = beatSafe - start;
                        if (Mathf.Abs(toSafe.x) + Mathf.Abs(toSafe.y) == 1)
                        {
                            _lastDecision = "박자 빈 칸으로";
                            dir = toSafe;
                            return true;
                        }
                    }
                    var clones = _room.Clones.Where(c => c != null).Select(c => c.GridPos).ToList();
                    if (clones.Count == 0)
                        return false;
                    // 10-15: 분신 물결이 체력 10%마다·30턴 제한이 되고 X자가 지그재그와 번갈아 나와서, 한 번의 X자로 분신을 되도록 많이 베는 자리를 찾는다.
                    // 대각선 줄에 걸리는 분신 수가 가장 많은 칸(가까운 6걸음 안)으로 가서 기다린다. X자 줄은 벽에서 끊기니 벽 너머는 안 센다.
                    int ClonesOnDiagonals(Vector2Int c) => clones.Count(k => Mathf.Abs(k.x - c.x) == Mathf.Abs(k.y - c.y)
                                                                              && Mathf.Abs(k.x - c.x) >= 2 && DiagonalClear(map, c, k));
                    var best = 0;
                    foreach (var c in CellsWithin(start, 6, passable))
                        best = Mathf.Max(best, ClonesOnDiagonals(c));
                    if (best == 0)
                        return false;
                    if (ClonesOnDiagonals(start) >= best)
                    {
                        _lastDecision = "분신 대각선 대기";
                        return true;
                    }
                    bool OnDiagonal(Vector2Int c) => ClonesOnDiagonals(c) >= best;
                    var step = FirstStepTo(OnDiagonal, passable);
                    if (!step.HasValue)
                        return false;
                    _lastDecision = "분신 대각선으로";
                    dir = step;
                    return true;
                }
                case BossBrain.MirrorStage when _room.MirrorPhase == 2 && _room.ReflectionPos.HasValue:
                {
                    // 10층 내 거울상 - 방 가운데 세로줄 가까이(거울 속 나와 2~4칸) 서서 거울 파편·기사 주변 공격이 거울 속 나를 덮게 한다.
                    // 기사 바로 옆은 평타에 한 방이라 피한다.
                    // 10-16: 보스 체력이 다음 단계 하한(25%)에 막혀 있으면 때려 봐야 소용없다 - 그때는 절대 붙어 싸우지 않고
                    // 가운데 줄 자리로 가거나, 갈 데가 없으면 보스에게서 떨어진 칸으로 비킨다(예전엔 막힌 보스를 계속 때리다 평타에 죽었다).
                    var boss = _room.Enemies.FirstOrDefault(e => e != null && e.IsBoss && !e.Stats.IsDead);
                    var pinned = boss != null && boss.Stats.CurrentHealth <= boss.Stats.HealthFloor + 0.5f;
                    var w = map.Width;
                    bool Spot(Vector2Int c)
                    {
                        var gap = Mathf.Abs(w - 1 - 2 * c.x);
                        return gap >= 2 && gap <= 4 && (boss == null || GridMap.FootprintDistance(boss, c) > 1);
                    }
                    if (Spot(start))
                    {
                        _lastDecision = "거울 속 나 근처 대기";
                        return true;
                    }
                    var step = FirstStepTo(Spot, passable);
                    if (step.HasValue)
                    {
                        _lastDecision = "가운데 줄로";
                        dir = step;
                        return true;
                    }
                    if (!pinned || boss == null)
                        return false;
                    var away = FirstStepTo(c => GridMap.FootprintDistance(boss, c) > 2, passable);
                    if (away.HasValue)
                    {
                        _lastDecision = "막힌 보스에게서 떨어지기";
                        dir = away;
                        return true;
                    }
                    _lastDecision = "막힌 보스 - 대기";
                    return true;
                }
                case BossBrain.MirrorStage when _room.MirrorPhase == 3 && _room.LightMirrors.Count > 0:
                {
                    // 10층 빛 - 틀린 거울부터 돌리고(붙어서 밀기), 다 맞으면 마지막 빛줄기 너머 2칸에 서서 기사가 줄을 건너오게 한다.
                    var mirrors = _room.LightMirrors;
                    var solution = _room.LightSolution;
                    var wrong = mirrors.Keys.Where(k => mirrors[k] != solution[k]).ToList();
                    if (wrong.Count > 0)
                    {
                        foreach (var d in Directions)
                            if (wrong.Contains(start + d))
                            {
                                _lastDecision = "거울 돌리기";
                                dir = d;
                                return true;
                            }
                        var toMirror = FirstStepTo(c => Directions.Any(d => wrong.Contains(c + d)), passable);
                        if (!toMirror.HasValue)
                            toMirror = FirstStepTo(c => Directions.Any(d => wrong.Contains(c + d)), map.IsWalkable);
                        if (!toMirror.HasValue)
                            return false;
                        _lastDecision = "거울로";
                        dir = toMirror;
                        return true;
                    }
                    var line = _room.LightFinalLine;
                    var boss = _room.Enemies.FirstOrDefault(e => e != null && e.IsBoss && !e.Stats.IsDead);
                    if (line.Count == 0 || boss == null)
                        return false;
                    var ld = _room.LightFinalDir;
                    var normal = new Vector2Int(Mathf.Abs(ld.y), Mathf.Abs(ld.x)); // 줄에 수직인 축
                    var origin = line[0];
                    int Side(Vector2Int c) => (c.x - origin.x) * normal.x + (c.y - origin.y) * normal.y;
                    var bossSide = System.Math.Sign(Side(boss.GridPos));
                    int Along(Vector2Int c) => (c.x - origin.x) * ld.x + (c.y - origin.y) * ld.y;
                    var lastAlong = Along(line[line.Count - 1]);
                    bool LureSpot(Vector2Int c)
                    {
                        var side = Side(c);
                        var along = Along(c);
                        return Mathf.Abs(side) == 2 && (bossSide == 0 || System.Math.Sign(side) != bossSide)
                               && along >= 1 && along <= lastAlong && GridMap.FootprintDistance(boss, c) > 1;
                    }
                    if (LureSpot(start))
                    {
                        _lastDecision = "빛줄기 너머 대기";
                        return true;
                    }
                    var lure = FirstStepTo(LureSpot, passable);
                    if (!lure.HasValue)
                        return false;
                    _lastDecision = "빛줄기 너머로";
                    dir = lure;
                    return true;
                }
                case BossBrain.MirrorStage when _room.MirrorPhase == 1:
                {
                    // 10층 거울상 - 거울상 몸에 붙어 서서 진짜의 예고 공격(플레이어 조준 패턴)이 거울상을 덮게 한다. 진짜가 옆에 있으면 평소처럼 때린다.
                    var fakes = _room.MirrorFakes.Where(f => f != null && !f.Stats.IsDead).ToList();
                    if (fakes.Count == 0)
                        return false;
                    bool NextToFake(Vector2Int c) => fakes.Any(f => f.IsAdjacentTo(c));
                    if (NextToFake(start))
                    {
                        if (_room.Enemies.Any(e => e != null && e.IsBoss && !e.Stats.IsDead && e.IsAdjacentTo(start)))
                            return false;
                        _lastDecision = "거울상 옆 대기";
                        return true;
                    }
                    var step = FirstStepTo(NextToFake, passable);
                    if (!step.HasValue)
                        return false;
                    _lastDecision = "거울상 옆으로";
                    dir = step;
                    return true;
                }
            }
            return false;
        }

        /// <summary>플레이어 칸에서 passable 칸만 밟는 BFS로, isGoal을 만족하는 가장 가까운 칸까지의 첫 걸음 방향.</summary>
        private static readonly HashSet<Vector2Int> AdjacentAnyBuffer = new HashSet<Vector2Int>();
        private static readonly HashSet<Vector2Int> AdjacentFlankBuffer = new HashSet<Vector2Int>();
        private static readonly Dictionary<Vector2Int, Vector2Int> FirstStepBuffer = new Dictionary<Vector2Int, Vector2Int>();
        private static readonly Queue<Vector2Int> QueueBuffer = new Queue<Vector2Int>();

        /// <summary>목표까지 걸음 수가 1 줄어드는 첫 걸음들 중 inLine(궁수가 쏠 수 있는 칸)이 아닌 쪽을 먼저 고른다 - 없으면 줄 위라도 간다.</summary>
        private Vector2Int? ArcherAwareStep(Func<Vector2Int, bool> isGoal, Func<Vector2Int, bool> passable, Func<Vector2Int, bool> inLine)
        {
            var start = _player.GridPos;
            Vector2Int? best = null;
            var bestSteps = int.MaxValue;
            var bestInLine = true;
            foreach (var d in Directions)
            {
                var next = start + d;
                if (!passable(next))
                    continue;
                var steps = StepsToGoal(next, start, isGoal, passable);
                if (steps < 0)
                    continue;
                var line = inLine(next);
                if (steps < bestSteps || (steps == bestSteps && bestInLine && !line))
                {
                    best = d;
                    bestSteps = steps;
                    bestInLine = line;
                }
            }
            return best;
        }

        /// <summary>from에서 목표 칸까지 걸음 수(BFS, from이 목표면 0, 못 가면 -1). exclude(플레이어 자리)는 지나가지 않는다.</summary>
        private static int StepsToGoal(Vector2Int from, Vector2Int exclude, Func<Vector2Int, bool> isGoal, Func<Vector2Int, bool> passable)
        {
            var dist = new Dictionary<Vector2Int, int> { [from] = 0 };
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (isGoal(cur))
                    return dist[cur];
                foreach (var d in Directions)
                {
                    var next = cur + d;
                    if (next == exclude || dist.ContainsKey(next) || !passable(next))
                        continue;
                    dist[next] = dist[cur] + 1;
                    queue.Enqueue(next);
                }
            }
            return -1;
        }

        private Vector2Int? FirstStepTo(Func<Vector2Int, bool> isGoal, Func<Vector2Int, bool> passable)
        {
            var start = _player.GridPos;
            var firstStep = FirstStepBuffer;
            var queue = QueueBuffer;
            firstStep.Clear();
            queue.Clear();
            foreach (var d in Directions)
            {
                var next = start + d;
                if (!passable(next))
                    continue;
                firstStep[next] = d;
                queue.Enqueue(next);
            }

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (isGoal(cur))
                    return firstStep[cur];
                foreach (var d in Directions)
                {
                    var next = cur + d;
                    if (next == start || firstStep.ContainsKey(next) || !passable(next))
                        continue;
                    firstStep[next] = firstStep[cur];
                    queue.Enqueue(next);
                }
            }
            return null;
        }

        /// <summary>start에서 maxSteps걸음 안에 갈 수 있는 칸(start 포함) - BFS.</summary>
        private static List<Vector2Int> CellsWithin(Vector2Int start, int maxSteps, Func<Vector2Int, bool> passable)
        {
            var dist = new Dictionary<Vector2Int, int> { [start] = 0 };
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                if (dist[c] >= maxSteps)
                    continue;
                foreach (var d in Directions)
                {
                    var n = c + d;
                    if (dist.ContainsKey(n) || !passable(n))
                        continue;
                    dist[n] = dist[c] + 1;
                    queue.Enqueue(n);
                }
            }
            return dist.Keys.ToList();
        }

        /// <summary>a에서 b까지 대각선 사이 칸(양 끝 제외)에 벽이 없는지 - X자 베기 줄이 닿는지.</summary>
        private static bool DiagonalClear(GridMap map, Vector2Int a, Vector2Int b)
        {
            var step = new Vector2Int(Math.Sign(b.x - a.x), Math.Sign(b.y - a.y));
            for (var p = a + step; p != b; p += step)
                if (map.IsWall(p))
                    return false;
            return true;
        }

        /// <summary>궁수 여러 마리가 동시에 쏠 수 있는 칸을 지날 때 한 칸당 추가 비용(쏠 수 있는 궁수 수만큼 곱함).
        /// 한 칸 우회가 1이니, 4면 "두 발 맞는 칸 하나 = 8칸 돌아가기"만큼 피한다.</summary>
        private const int CrossfireStepCost = 4;

        /// <summary>궁수 두 마리의 한 턴 피해 × 이 턴 수보다 체력이 많으면 십자포화를 무시하고 돌진한다.</summary>
        private const int CrossfireDangerTurns = 4;

        /// <summary>적 체력 합이 이 턴 수 동안 안 줄면 십자포화 회피를 포기하고 돌진한다(제자리 왕복 방지).</summary>
        private const int CrossfireGiveUpTurns = 12;

        /// <summary>EnemyActor.CanShoot과 같은 규칙 - 같은 줄, 거리 2~RangedAttackRange, 사이에 벽 없음(몹은 통과).</summary>
        private static bool ArcherCanShoot(GridMap map, Vector2Int from, Vector2Int target, int range = EnemyActor.RangedAttackRange)
        {
            var diff = target - from;
            if (diff.x != 0 && diff.y != 0)
                return false;
            var dist = Mathf.Abs(diff.x) + Mathf.Abs(diff.y);
            if (dist < 2 || dist > range)
                return false;
            var step = new Vector2Int(Math.Sign(diff.x), Math.Sign(diff.y));
            for (var p = from + step; p != target; p += step)
            {
                if (map.IsWall(p))
                    return false;
            }
            return true;
        }

        /// <summary>FirstStepTo의 가중치 버전(다익스트라) - 칸을 밟을 때마다 1 + extraCost(칸). 예전엔 매번 최소값을 선형 탐색했는데
        /// 방이 18x18까지 커지면서 칸 수의 제곱이 돼 봇이 절반 속도로 떨어져서 이진 힙(오래된 항목은 꺼낼 때 건너뜀)으로 바꿨다.</summary>
        private Vector2Int? CheapestFirstStepTo(Func<Vector2Int, bool> isGoal, Func<Vector2Int, bool> passable,
            Func<Vector2Int, int> extraCost)
        {
            var start = _player.GridPos;
            var cost = new Dictionary<Vector2Int, int>();
            var firstStep = new Dictionary<Vector2Int, Vector2Int>();
            var done = new HashSet<Vector2Int>();
            var heap = new List<(int Cost, Vector2Int Cell)>();
            foreach (var d in Directions)
            {
                var next = start + d;
                if (!passable(next))
                    continue;
                cost[next] = 1 + extraCost(next);
                firstStep[next] = d;
                HeapPush(heap, (cost[next], next));
            }

            while (true)
            {
                if (heap.Count == 0)
                    return null;
                var (best, cur) = HeapPop(heap);
                if (done.Contains(cur) || best != cost[cur])
                    continue; // 더 싼 값으로 이미 갱신된 오래된 항목
                if (isGoal(cur))
                    return firstStep[cur];
                done.Add(cur);

                foreach (var d in Directions)
                {
                    var next = cur + d;
                    if (next == start || done.Contains(next) || !passable(next))
                        continue;
                    var c = best + 1 + extraCost(next);
                    if (!cost.TryGetValue(next, out var old) || c < old)
                    {
                        cost[next] = c;
                        firstStep[next] = firstStep[cur];
                        HeapPush(heap, (c, next));
                    }
                }
            }
        }

        private static void HeapPush(List<(int Cost, Vector2Int Cell)> heap, (int Cost, Vector2Int Cell) item)
        {
            heap.Add(item);
            var i = heap.Count - 1;
            while (i > 0)
            {
                var parent = (i - 1) / 2;
                if (heap[parent].Cost <= heap[i].Cost)
                    break;
                (heap[parent], heap[i]) = (heap[i], heap[parent]);
                i = parent;
            }
        }

        private static (int Cost, Vector2Int Cell) HeapPop(List<(int Cost, Vector2Int Cell)> heap)
        {
            var top = heap[0];
            var last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);
            var i = 0;
            while (true)
            {
                var l = i * 2 + 1;
                if (l >= heap.Count)
                    break;
                var r = l + 1;
                var min = r < heap.Count && heap[r].Cost < heap[l].Cost ? r : l;
                if (heap[i].Cost <= heap[min].Cost)
                    break;
                (heap[i], heap[min]) = (heap[min], heap[i]);
                i = min;
            }
            return top;
        }

        // ===================== 맵 스냅샷 =====================

        /// <summary>매 턴 행동 직후(몹 턴까지 끝난 상태) 맵을 버퍼에 쌓는다 - 사망 시 "죽기 직전 몇 턴"을 보여주기 위해.
        /// 마지막 한 장은 죽은 순간 그대로라 MapFramesBeforeDeath + 1장을 유지한다.</summary>
        private readonly Stopwatch _rememberWatch = new Stopwatch();

        private void RememberMap()
        {
            _rememberWatch.Start();
            try { RememberMapCore(); }
            finally { _rememberWatch.Stop(); }
        }

        private void RememberMapCore()
        {
            if (_room == null || _room.Map == null)
                return;
            // 가장 오래된 장을 다시 써서 매 턴 배열/문자열을 새로 만들지 않는다(10-19 100판: 맵 기록이 131초)
            var reuse = _recentMaps.Count > MapFramesBeforeDeath ? _recentMaps.Dequeue() : null;
            _recentMaps.Enqueue(CaptureMap(null, reuse, _attemptTurns + 1));
            while (_recentMaps.Count > MapFramesBeforeDeath + 1)
                _recentMaps.Dequeue();
        }

        private void LogDeathMaps()
        {
            if (_recentMaps.Count == 0)
                return;
            Log($"  --- {_run.Index}판 사망 #{_stageDeaths} 직전 맵 ({_room.RoomName}) ---");
            foreach (var frame in _recentMaps)
                Log(frame.Render());
            _recentMaps.Clear();
        }

        /// <summary>현재 방을 글자로 그린다. 위쪽이 y가 큰 쪽(화면과 같은 방향).
        /// P 플레이어(!는 예고 칸 위) / M 근접 몹 / A 궁수 / B 보스 / m 졸개 / E 이벤트 / # 벽 / x 보스 예고 칸 / . 빈 칸,
        /// 아래에 몹별 좌표와 HP.</summary>
        private string RenderMap(string title) => CaptureMap(title).Render();

        /// <summary>맵 한 장을 문자열로 만들기 전의 가벼운 사본 - 칸 글자 배열 + 몹 목록 값만 복사해둔다.</summary>
        private sealed class MapFrame
        {
            public string Title; // null이면 "턴 {Turn}"
            public int Turn;
            public string RoomName;
            public Vector2Int PlayerPos;
            public float Hp, MaxHp;
            public int Width, Height;
            public char[] Cells;
            public readonly List<(char Kind, Vector2Int Pos, float Hp)> Enemies = new List<(char, Vector2Int, float)>();

            public string Render()
            {
                var sb = new StringBuilder();
                var title = Title ?? "턴 " + Turn;
                sb.Append($"  [{title}] {RoomName} | 플레이어 ({PlayerPos.x},{PlayerPos.y}) HP {Hp:0}/{MaxHp:0}\n");
                for (var y = Height - 1; y >= 0; y--)
                {
                    sb.Append("    ");
                    for (var x = 0; x < Width; x++)
                        sb.Append(Cells[y * Width + x]).Append(' ');
                    sb.Append('\n');
                }
                sb.Append($"    적: {string.Join("  ", Enemies.Select(e => $"{e.Kind}({e.Pos.x},{e.Pos.y}) HP{e.Hp:0}"))}");
                return sb.ToString();
            }
        }

        private MapFrame CaptureMap(string title, MapFrame reuse = null, int turn = 0)
        {
            var map = _room.Map;
            var frame = reuse ?? new MapFrame();
            frame.Title = title;
            frame.Turn = turn;
            frame.RoomName = _room.RoomName;
            frame.PlayerPos = _player.GridPos;
            frame.Hp = _player.Stats.CurrentHealth;
            frame.MaxHp = _player.Stats.MaxHealth;
            frame.Width = map.Width;
            frame.Height = map.Height;
            if (frame.Cells == null || frame.Cells.Length != map.Width * map.Height)
                frame.Cells = new char[map.Width * map.Height];

            for (var y = map.Height - 1; y >= 0; y--)
            {
                for (var x = 0; x < map.Width; x++)
                {
                    var cell = new Vector2Int(x, y);
                    var actor = map.GetActorAt(cell);
                    var c = actor switch
                    {
                        PlayerActor _ => _room.DangerTiles.Contains(cell) ? '!' : 'P',
                        EnemyActor e => EnemyChar(e),
                        RoomEventActor _ => 'E',
                        NpcActor _ => 'N',
                        _ => map.IsWall(cell) ? '#' : _room.DangerTiles.Contains(cell) ? 'x' : '.',
                    };
                    frame.Cells[y * map.Width + x] = c;
                }
            }

            frame.Enemies.Clear();
            var enemies = _room.Enemies;
            for (var i = 0; i < enemies.Count; i++)
                if (enemies[i] is var e && e != null && !e.Stats.IsDead)
                    frame.Enemies.Add((EnemyChar(e), e.GridPos, e.Stats.CurrentHealth));
            return frame;
        }

        private string StatLine()
        {
            var s = _player.Stats;
            return $"Lv{_player.Levels.Level} HP {s.CurrentHealth:0}/{s.MaxHealth:0} ATK {s.AttackPower:0.#} 치명 {s.CriticalChanceRate * 100f:0}%(배율 {s.CriticalDamageMultiplier * 100f:0}%) " +
                   $"피감 {s.DamageReductionRate * 100f:0}% 흡혈 {s.LifeStealRate * 100f:0}% 수호막 {s.RoomShieldCardRate * 100f:0.#}% 처치회복 {s.KillHealRate * 100f:0}% " +
                   $"경험치+{s.EffectiveExpBonus * 100f:0}% 골드+{s.EffectiveGoldBonus * 100f:0}% | 골드 {GoldWallet.Gold}";
        }

        // ===================== 판 종료 / 세션 종료 =====================

        /// <summary>현재 판을 결과에 기록하고, 다음 프레임에 다음 판(또는 세션 종료)으로 넘어가게 표시한다.</summary>
        private void EndRun(string reason, bool completed)
        {
            if (_run == null || _runEnding)
                return;
            if (_handoff)
            {
                // 목표 층 전에 막힘(사망 한도·끼임·시간 제한) - 판을 끝내지 않고 지금 자리에서 넘긴다.
                HandOff($"{_handoffStage}층 도착 전에 멈춤({StageProgress.CurrentStage}층) - {reason}");
                return;
            }

            _run.EndReason = reason;
            _run.Completed = completed;
            _run.ReachedStage = StageProgress.CurrentStage;
            _run.FinalLevel = _lastKnownLevel;
            _run.Seconds = Time.realtimeSinceStartup - _runStartTime;
            CollectFinalState(_run);
            if (_relicTest)
            {
                _run.RelicTriggers = _run.TestRelic.HasValue && _relicMarkStart != null
                    ? Relics.Triggered[(int)_run.TestRelic.Value] - _relicMarkStart[(int)_run.TestRelic.Value] : 0;
                _run.Errors = _errorCount - _run.ErrorsAtStart;
            }
            _results.Add(_run);
            Ev("run_end", ("reason", reason), ("completed", completed), ("deaths", _run.TotalDeaths),
                ("gold_earned", _run.GoldEarned), ("seconds", _run.Seconds), ("kills", KillDict(_run.Kills)));
            _events?.Flush();

            Debug.Log($"[AutoPlayBot] {_run.Index}/{SessionRuns}판 종료 - 사망 {_run.TotalDeaths}회");
            Log($"{_run.Index,3}판 종료: {reason} | {_run.Seconds:0.0}초, {_run.TotalTurns}턴, 사망 {_run.TotalDeaths}회, " +
                $"획득 골드 {_run.GoldEarned}, 최종 Lv{_run.FinalLevel} | 최종 장비: {EquipLine()}");
            Log($"      {PurchaseLine(_run)}");
            Log($"      처치 {_run.Kills.Sum()}마리: {string.Join(" ", Enumerable.Range(0, KillNames.Length).Select(i => $"{KillNames[i]} {_run.Kills[i]}"))}");

            _runEnding = true;
        }

        private void CollectFinalState(RunResult r)
        {
            r.ItemObtained = (int[])Inventory.ObtainedCount.Clone();
            r.ItemUsed = (int[])Inventory.UsedCount.Clone();
            // 판 시작 때 골드 0으로 초기화하므로 "번 골드 = 남은 골드 + 쓴 골드 + 뺏긴 골드"가 정확하다
            // (프레임 단위 증가 추적은 한 프레임 안에서 벌고 뺏기면 덜 잡힌다).
            r.GoldEarned = GoldWallet.Gold + r.GoldSpentGacha + r.GoldSpentPotion + r.GoldSpentMerchant + r.GoldLostDeath;

            foreach (ItemSlot slot in Enum.GetValues(typeof(ItemSlot)))
            {
                var i = (int)slot;
                r.TotalPulls[i] = GachaSystem.GetPullCount(slot);
                r.ShopLevels[i] = GachaSystem.GetShopLevel(slot);
                if (EquipmentWallet.GetEquipped(slot) >= ItemGrade.Eternal) // Unknown(대장장이 세트)도 영원 이상으로 센다
                    r.EternalCount++;
            }
            for (var i = 0; i < PotionOrder.Length; i++)
                r.Potions[i] = StatPotionWallet.GetCount(PotionOrder[i]);

            r.PatternResolves = BossBrain.PatternResolveCount;
            r.Enrages = BossBrain.EnrageCount;
            r.Heals = EnemyActor.HealCount;
            r.Charges = EnemyActor.ChargeCount;
            r.ChargeHits = EnemyActor.ChargeHitCount;
            r.Blinks = EnemyActor.BlinkCount;
            r.Knights = RoomController.KnightSpawnCount;
            r.KnightKills = RoomController.KnightKillCount;
            r.KnightReads = EnemyActor.KnightReadCount;
            r.KnightSlashes = EnemyActor.KnightSlashCount;
            r.KnightSlashHits = EnemyActor.KnightSlashHitCount;
            r.KnightEchoes = EnemyActor.KnightEchoCount;
            r.KnightEchoHits = EnemyActor.KnightEchoHitCount;
            r.RelicReads = CharacterStats.KnightMemoryReadCount;
            r.SmithForged = Blacksmith.Current == Blacksmith.Stage.Done;
            r.OgreFalls = RoomController.OgreFallCount;
            r.GolemCrystalBreaks = RoomController.GolemCrystalBreakCount;
            r.GolemBlastKills = RoomController.GolemBlastKillCount;
            r.GolemRubbleBreaks = RoomController.GolemRubbleBreakCount;
            r.BoarCrashes = BossBrain.BoarCrashCount;
            r.BoarDeadlineKills = RoomController.BoarDeadlineKillCount;
            r.OgreHoleFills = RoomController.OgreHoleFillCount;
            r.DoomTransfers = RoomController.DoomTransferCount;
            r.DoomOrbHits = RoomController.DoomOrbHitCount;
            r.OgreCollapseKills = RoomController.OgreCollapseKillCount;
            r.GimmickKills = (int[])RoomController.GimmickKills.Clone();
            r.MirrorPhaseKills = (int[])RoomController.MirrorPhaseKills.Clone();
            r.PlayerCracks = RoomController.PlayerCrackCount;
            r.Splits = RoomController.SplitCount;
            r.Puzzles = RoomController.PuzzleClearCount;
            r.PatternHits = BossBrain.PatternHitCount;

            if (_player != null && _player.Stats != null)
            {
                r.FinalAttack = _player.Stats.AttackPower;
                r.FinalMaxHealth = _player.Stats.MaxHealth;
                r.FinalCritChance = _player.Stats.CriticalChanceRate;
                r.FinalCritMultiplier = _player.Stats.CriticalDamageMultiplier;
            }
        }

        private static string PurchaseLine(RunResult r)
        {
            var pulls = string.Join(" ", Enumerable.Range(0, 3).Select(i =>
                $"{SlotNames[i]} {r.TotalPulls[i]}개(1회 {r.SinglePulls[i]}/10연차 {r.MultiPulls[i]}, 상점Lv{r.ShopLevels[i]})"));
            return $"뽑기: {pulls} | 영약: 공{r.Potions[0]} 체{r.Potions[1]} 치{r.Potions[2]} | 레벨업 {r.LevelUps}회 | " +
                   $"골드 사용: 뽑기 {r.GoldSpentGacha} / 영약 {r.GoldSpentPotion} / 데스패널티 {r.GoldLostDeath} | " +
                   $"최종 ATK {r.FinalAttack:0} 최대HP {r.FinalMaxHealth:0} 치명 {r.FinalCritChance * 100f:0}%(배율 {r.FinalCritMultiplier * 100f:0}%) | " +
                   $"보스 예고공격 {r.PatternResolves}회 중 {r.PatternHits}회 맞음(회피 이동 {r.Dodges}, 대기 {r.Waits}) | " +
                   $"이벤트: {string.Join(" ", Enumerable.Range(0, EventNames.Length).Select(i => $"{EventNames[i]} {r.Events[i]}"))} | " +
                   $"NPC: 상인 {r.MerchantsMet} 모험가 {r.WanderersMet} 거래상 {r.CurseNpcsMet}(계약 {r.CursesTaken}) 대화 {r.NpcTalks} | 상인 구매 " +
                   $"{string.Join(" ", Enumerable.Range(0, 4).Select(i => $"{StockKindNames[i]} {r.MerchantBuys[i]}"))} ({r.GoldSpentMerchant}G) | " +
                   $"모험가 의뢰 수락 {r.QuestAccepted} 완료 {r.QuestCompleted} | " +
                   $"슬롯 이용권 {r.SlotTicketSpins}판 → {r.SlotTicketPayout}G | 노인 보상 {r.LobbyQuestGold}G";
        }

        private static float Percentile(List<float> values, float p)
        {
            var sorted = values.OrderBy(v => v).ToList();
            var idx = Mathf.Clamp(Mathf.RoundToInt(p * (sorted.Count - 1)), 0, sorted.Count - 1);
            return sorted[idx];
        }

        private void LogStageTestSummary()
        {
            Log("층 | 시작 상태 | 보스 배율 | 시도 | 클리어 | 사망 평균 | 중앙값 | 상위10% | 무사망 클리어 | 보스방 사망 비율 | 턴 평균");
            foreach (var group in _results.GroupBy(r => (r.TestStage, r.TestPower, r.TestScale))
                         .OrderBy(g => g.Key.TestStage).ThenBy(g => g.Key.TestPower).ThenBy(g => g.Key.TestScale))
            {
                var list = group.ToList();
                var deaths = list.Select(r => (float)r.TotalDeaths).ToList();
                var total = list.Sum(r => r.TotalDeaths);
                Log($"{group.Key.TestStage,2} | {group.Key.TestPower,2}층 입장 | ×{group.Key.TestScale:0.00} | {list.Count,3} | {list.Count(r => r.Completed),3} | {deaths.Average(),6:0.0} | {Percentile(deaths, 0.5f),4:0} | " +
                    $"{Percentile(deaths, 0.9f),4:0} | {list.Count(r => r.Completed && r.TotalDeaths == 0),3} | " +
                    $"{(total > 0 ? list.Sum(r => r.TestBossDeaths) * 100f / total : 0f),4:0}% | {list.Average(r => r.TotalTurns),6:0}");
            }
        }

        private void LogRelicTestSummary()
        {
            var baseline = _results.Where(r => !r.TestRelic.HasValue).ToList();
            var baseTurns = baseline.Count > 0 ? baseline.Average(r => r.TotalTurns) : 0.0;
            var baseDeaths = baseline.Count > 0 ? baseline.Average(r => r.TotalDeaths) : 0.0;
            Log($"--- 유물 테스트 결과 (유물마다 {TrialsPerCase}회) - 기준(유물 없음): 사망 평균 {baseDeaths:0.0}, 턴 평균 {baseTurns:0} ---");
            Log("유물 | 발동 합계 | 판당 발동 | 에러 | 클리어 | 사망 평균 | 턴 평균(기준 대비) | 확인할 것");
            var flagged = new List<string>();
            foreach (var group in _results.GroupBy(r => r.TestRelic))
            {
                var list = group.ToList();
                var name = group.Key.HasValue ? Relics.Name(group.Key.Value) : "(유물 없음)";
                var triggers = list.Sum(r => r.RelicTriggers);
                var errors = list.Sum(r => r.Errors);
                var turns = list.Average(r => r.TotalTurns);
                var delta = baseTurns > 0 ? (turns - baseTurns) / baseTurns * 100.0 : 0.0;
                var notes = new List<string>();
                if (group.Key.HasValue && triggers == 0)
                    notes.Add("발동 0");
                if (errors > 0)
                    notes.Add($"에러 {errors}");
                var stuck = list.Count(r => !r.Completed);
                if (stuck > 0)
                    notes.Add($"못 깸 {stuck}({string.Join(",", list.Where(r => !r.Completed).Select(r => r.EndReason).Distinct())})");
                Log($"{name} | {triggers} | {triggers / (float)list.Count:0.0} | {errors} | {list.Count(r => r.Completed)}/{list.Count} | " +
                    $"{list.Average(r => r.TotalDeaths):0.0} | {turns:0} ({delta:+0;-0;0}%) | {string.Join(" / ", notes)}");
                if (notes.Count > 0)
                    flagged.Add($"{name}: {string.Join(" / ", notes)}");
            }
            Log("");
            Log(flagged.Count == 0 ? "확인할 것 없음 - 모든 유물이 발동했고 에러가 없었다." : $"확인할 것 {flagged.Count}개:");
            foreach (var f in flagged)
                Log("  - " + f);
            foreach (var pair in _firstErrorByCase)
                Log($"  에러 예시 [{pair.Key}] {pair.Value}");
        }

        private void LogBossTrialSummary()
        {
            var n = _results.Count;
            if (n == 0)
                return;
            var wins = _results.Count(r => r.Completed);
            var deaths = _results.Where(r => !r.Completed && r.BossHpAtDeath >= 0f).ToList();
            var gimmick = _results.Count(r => !r.Completed && r.GimmickKills[_bossTrialStage] > 0);
            var power = _results[0].TestPower;
            Log($"--- {_bossTrialStage}층 보스방 반복 ({power}층 입장 기준 상태, 목숨 하나) ---");
            Log($"클리어 {wins}/{n} ({wins * 100f / n:0}%) | 사망 {n - wins}회 (그중 기믹 즉사 {gimmick}회)");
            if (_bossTrialStage == 8) // 10-28 벽 튕김·3연속 돌진
                Log($"벽 튕김 돌진 {BossBrain.BounceCount}회 (처박힘 {BossBrain.BounceCrashCount}) | 3연속 돌진 {BossBrain.ComboChargeCount3}회");
            if (wins > 0)
                Log($"클리어한 판 보스전 턴: 평균 {_results.Where(r => r.Completed).Average(r => r.BossTurns):0} / 중앙값 {Percentile(_results.Where(r => r.Completed).Select(r => (float)r.BossTurns).ToList(), 0.5f):0}");
            if (deaths.Count > 0)
            {
                Log($"죽은 판 보스전 턴: 평균 {deaths.Average(r => r.BossTurns):0} / 중앙값 {Percentile(deaths.Select(r => (float)r.BossTurns).ToList(), 0.5f):0}");
                int Band(float lo, float hi) => deaths.Count(r => r.BossHpAtDeath >= lo && r.BossHpAtDeath < hi);
                Log($"죽을 때 보스 남은 체력: 75% 이상 {Band(0.75f, 2f)} / 50~75% {Band(0.5f, 0.75f)} / 25~50% {Band(0.25f, 0.5f)} / 25% 미만 {Band(0f, 0.25f)}");
            }
        }

        private void LogSweepRecommendation()
        {
            Log("");
            Log("--- 목표 사망 수에 맞는 보스 배율 (BossPatternBalance 제안값) ---");
            Log("층 | 목표 사망 | 측정(배율:사망) | 찾은 배율 | 현재 값 → 제안 값");
            foreach (var group in _results.GroupBy(r => r.TestStage).OrderBy(g => g.Key))
            {
                var stage = group.Key;
                var points = group.GroupBy(r => r.TestScale).OrderBy(g => g.Key)
                    .Select(g => (Scale: g.Key, Deaths: (float)g.Average(r => r.TotalDeaths))).ToList();
                var target = TargetDeaths[stage];
                float found;
                if (target <= points[0].Deaths)
                    found = points[0].Scale;           // 가장 약하게 해도 목표보다 많이 죽음(범위 밖)
                else if (target >= points[points.Count - 1].Deaths)
                    found = points[points.Count - 1].Scale; // 가장 세게 해도 목표보다 적게 죽음(범위 밖)
                else
                {
                    found = points[0].Scale;
                    for (var i = 0; i < points.Count - 1; i++)
                    {
                        var (s0, d0) = points[i];
                        var (s1, d1) = points[i + 1];
                        if (target < Mathf.Min(d0, d1) || target > Mathf.Max(d0, d1) || Mathf.Approximately(d0, d1))
                            continue;
                        var t = (target - d0) / (d1 - d0);
                        found = Mathf.Exp(Mathf.Lerp(Mathf.Log(s0), Mathf.Log(s1), t));
                        break;
                    }
                }
                var edge = found <= points[0].Scale || found >= points[points.Count - 1].Scale ? " (측정 범위 끝 - 범위 넓혀 재측정 필요)" : "";
                var current = CurrentBossBalance[stage];
                Log($"{stage,2} | {target,4:0} | {string.Join(" ", points.Select(p => $"{p.Scale:0.00}:{p.Deaths:0.0}"))} | ×{found:0.00} | " +
                    $"{current:0.00} → {current * found:0.00}{edge}");
            }
        }

        private void FinishSession(string reason)
        {
            if (_sessionFinished)
                return;
            _sessionFinished = true;

            var n = _results.Count;
            Log("");
            Log($"================ 종료: {reason} ({n}판) ================");
            if (_stageTest)
            {
                if (_relicTest)
                    LogRelicTestSummary();
                else if (_bossTrial)
                    LogBossTrialSummary();
                else
                    LogStageTestSummary();
                LoopManager.ForceTestEvents = false;
                RoomController.ForceNpcForTest = false;
                LoopManager.BotStartAtBoss = false;
                if (_sweep)
                    LogSweepRecommendation();
                GameBootstrap.BossScaleForBotTest = 1f;
                _events?.Flush();
                Debug.Log($"[AutoPlayBot] 층별 순수 난이도 측정 종료 ({n}회)");
                UnityEditor.EditorPrefs.SetBool(EnabledPrefKey, false);
                UnityEditor.EditorPrefs.SetString(ModePrefKey, "");
                UnityEditor.EditorApplication.isPlaying = false;
                return;
            }
            WriteReference();
            var totalSec = Time.realtimeSinceStartup - _sessionStartTime;
            var totalTurns = _results.Sum(r => r.TotalTurns);
            Log($"속도: 전체 {totalSec:0}초 | 초당 {totalTurns / Mathf.Max(1f, totalSec):0}턴 | 턴 처리에 쓴 시간 {_simMs / 1000.0:0}초({_simMs / 10.0 / Mathf.Max(1f, totalSec):0}%) | " +
                $"프레임 {_simFrames}개(프레임당 {totalTurns / (float)Mathf.Max(1, _simFrames):0}턴) | 씬 로드 {_sceneLoads}회");
            var enemySec = RoomController.EnemyTurnWatch.Elapsed.TotalSeconds;
            var loadSec = RoomController.LoadRoomWatch.Elapsed.TotalSeconds;
            var rememberSec = _rememberWatch.Elapsed.TotalSeconds;
            var botSec = _simMs / 1000.0 - enemySec - loadSec - rememberSec;
            Log($"턴 처리 내역: 몹 턴 {enemySec:0}초 | 방 생성 {loadSec:0}초 | 맵 기록 {rememberSec:0}초 | 봇 판단·기타 {botSec:0}초 | " +
                $"턴 처리 밖(씬 로드·프레임) {totalSec - _simMs / 1000.0:0}초 | 턴당 {_simMs * 1000.0 / Mathf.Max(1, totalTurns):0}µs");

            if (n > 0)
            {
                if (DetailedLog)
                    Log("--- 판별 요약 ---");
                foreach (var r in DetailedLog ? _results : new List<RunResult>())
                    Log($"{r.Index}판: {(r.Completed ? "완주" : "실패")} | 도달 스테이지 {r.ReachedStage} | 사망 {r.TotalDeaths,3} | {r.TotalTurns,5}턴 | " +
                        $"최종 Lv{r.FinalLevel} | 골드 {r.GoldEarned} | {r.EndReason}");

                Log("");
                Log($"완주율 {_results.Count(r => r.Completed)}/{n} | 평균 사망 {_results.Average(r => r.TotalDeaths):0.0}회 | " +
                    $"평균 {_results.Average(r => r.TotalTurns):0}턴 | 평균 최종 Lv{_results.Average(r => r.FinalLevel):0.0} | " +
                    $"평균 획득 골드 {_results.Average(r => r.GoldEarned):0}");
                var deaths = _results.Select(r => (float)r.TotalDeaths).ToList();
                Log($"총 사망 분포: 최소 {deaths.Min():0} / 하위10% {Percentile(deaths, 0.1f):0} / 중앙값 {Percentile(deaths, 0.5f):0} / " +
                    $"상위10% {Percentile(deaths, 0.9f):0} / 최대 {deaths.Max():0}");
                var failed = _results.Where(r => !r.Completed).GroupBy(r => r.EndReason).Select(g => $"{g.Key} x{g.Count()}").ToList();
                if (failed.Count > 0)
                    Log($"실패 사유: {string.Join(", ", failed)}");

                Log("");
                Log("--- 구매/성장 평균 (판당) ---");
                for (var i = 0; i < 3; i++)
                {
                    var slot = i;
                    Log($"{SlotNames[slot]} 뽑기: 장비 {_results.Average(r => r.TotalPulls[slot]):0}개 (1회 {_results.Average(r => r.SinglePulls[slot]):0.0}번, " +
                        $"10연차 {_results.Average(r => r.MultiPulls[slot]):0.0}번) | 최종 상점Lv {_results.Average(r => r.ShopLevels[slot]):0.0}");
                }
                Log($"영약: 공격력 {_results.Average(r => r.Potions[0]):0.0}개 / 체력 {_results.Average(r => r.Potions[1]):0.0}개 / 치명타 {_results.Average(r => r.Potions[2]):0.0}개");
                Log($"레벨업 {_results.Average(r => r.LevelUps):0.0}회 | 최종 영원 장비 {_results.Average(r => r.EternalCount):0.0}/3개 " +
                    $"(3개 모두 영원인 판 {_results.Count(r => r.EternalCount == 3)}/{n})");
                Log($"골드: 획득 {_results.Average(r => r.GoldEarned):0} / 뽑기 사용 {_results.Average(r => r.GoldSpentGacha):0} / " +
                    $"영약 사용 {_results.Average(r => r.GoldSpentPotion):0} / 상인 사용 {_results.Average(r => r.GoldSpentMerchant):0} / 데스 패널티로 잃음 {_results.Average(r => r.GoldLostDeath):0}");
                var resolves = _results.Sum(r => r.PatternResolves);
                var hits = _results.Sum(r => r.PatternHits);
                Log($"보스 예고 공격: 판당 {_results.Average(r => r.PatternResolves):0}회 발동, 적중률 {(resolves > 0 ? hits * 100f / resolves : 0f):0}% | 광폭화 판당 {_results.Average(r => r.Enrages):0}회");
                Log($"궁수 십자포화 우회: 판당 {_results.Average(r => r.CrossfireDetours):0}회");
                Log($"스킬(판당): 회전 베기 {_results.Average(r => r.Spins):0}회 / 대시 공격 {_results.Average(r => r.DashStrikes):0}회 / 대시 회피 {_results.Average(r => r.DashDodges):0.0}회");
                Log($"새 몹(판당): 거미줄 속박 {_results.Average(r => r.RootedTurns):0}턴 / 방패 옆으로 돌기 {_results.Average(r => r.ShieldFlanks):0}회 / 방패 정면 타격 {_results.Average(r => r.ShieldBlocks):0}회");
                Log($"처치(판당): 합계 {_results.Average(r => r.Kills.Sum()):0} (중앙값 {Percentile(_results.Select(r => (float)r.Kills.Sum()).ToList(), 0.5f):0}) | " +
                    string.Join(" / ", Enumerable.Range(0, KillNames.Length).Select(i => $"{KillNames[i]} {_results.Average(r => r.Kills[i]):0.#}")));
                var charges = _results.Sum(r => r.Charges);
                Log($"5층+ 새 몹(판당): 치유사 회복 {_results.Average(r => r.Heals):0}회 / 돌진 {_results.Average(r => r.Charges):0}회(적중 {(charges > 0 ? _results.Sum(r => r.ChargeHits) * 100f / charges : 0f):0}%) / " +
                    $"도적 순간이동 {_results.Average(r => r.Blinks):0}회 / 분열 {_results.Average(r => r.Splits):0}회");
                var knightSlashes = _results.Sum(r => r.KnightSlashes);
                Log($"히든 몹 기억하는 기사(판당): 등장 {_results.Average(r => r.Knights):0.00}회 / 처치 {_results.Average(r => r.KnightKills):0.00}회 / 간파 {_results.Average(r => r.KnightReads):0.0}회 / " +
                    $"강타 {_results.Average(r => r.KnightSlashes):0.0}회(적중 {(knightSlashes > 0 ? _results.Sum(r => r.KnightSlashHits) * 100f / knightSlashes : 0f):0}%) / 기억 재현 {_results.Average(r => r.KnightEchoes):0.0}회(적중 {(_results.Sum(r => r.KnightEchoes) > 0 ? _results.Sum(r => r.KnightEchoHits) * 100f / _results.Sum(r => r.KnightEchoes) : 0f):0}%) / 유물로 피함 {_results.Average(r => r.RelicReads):0.0}회 / " +
                    $"처치한 판 {_results.Count(r => r.KnightKills > 0)}/{_results.Count}");
                Log($"2층 오우거 균열(판당): 오우거가 빠짐 {_results.Average(r => r.OgreFalls):0.0}회 / 봇이 빠짐 {_results.Average(r => r.PlayerCracks):0.0}회 | 3층 수정 깸 {_results.Average(r => r.GolemCrystalBreaks):0.0}회(폭발 즉사 {_results.Average(r => r.GolemBlastKills):0.0}회, 바위 깨짐 {_results.Average(r => r.GolemRubbleBreaks):0.0}개) | 1층 멧돼지 기둥 충돌 {_results.Average(r => r.BoarCrashes):0.0}회(제한 턴 즉사 {_results.Average(r => r.BoarDeadlineKills):0.0}회) | 2층 구멍 메움 {_results.Average(r => r.OgreHoleFills):0.0}회(붕괴 즉사 {_results.Average(r => r.OgreCollapseKills):0.0}회) | 9층 낙인 옮김 {_results.Average(r => r.DoomTransfers):0.0}회(구체에 맞음 {_results.Average(r => r.DoomOrbHits):0.0}회)");
                Log("4~10층 기믹 즉사(판당): " + string.Join(" / ", Enumerable.Range(4, 7).Select(s => $"{s}층 {_results.Average(r => r.GimmickKills[s]):0.0}")) +
                    " | 10층 단계별: " + string.Join(" / ", new[] { "거울상", "내 거울상", "빛", "발악" }.Select((n, i) => $"{n} {_results.Average(r => r.MirrorPhaseKills[i + 1]):0.0}")));
                var forged = _results.Where(r => r.SmithForged).ToList();
                Log($"히든 NPC 대장장이(판당): 만남 {_results.Average(r => r.SmithsMet):0.00}회 / Unknown 세트 받은 판 {forged.Count}/{_results.Count}" +
                    (forged.Count > 0 ? $" (받은 층 평균 {forged.Average(r => r.SmithForgeStage):0.0})" : ""));
                Log($"퍼즐·미니게임 방(판당): {_results.Average(r => r.Puzzles):0.0}개 - 봇은 성공으로 치고 넘어감(레벨업 카드 같은 수)");
                var bombs = _results.Sum(r => r.BombExplosions);
                Log($"아이템(판당): 얻음 {_results.Average(r => r.ItemObtained.Sum()):0.0}개 / 씀 {_results.Average(r => r.ItemUsed.Sum()):0.0}개 | 종류별 씀(전체) " +
                string.Join(" ", Enumerable.Range(0, ItemInfo.Count).Select(i => $"{ItemInfo.Name((ItemType)i)} {_results.Sum(r => r.ItemUsed[i])}")));
            Log($"폭발병(판당): 폭발 {_results.Average(r => r.BombExplosions):0.0}회, 플레이어 적중 {(bombs > 0 ? _results.Sum(r => r.BombHits) * 100f / bombs : 0f):0}%");
                Log($"방 이벤트(판당): {string.Join(" / ", Enumerable.Range(0, EventNames.Length).Select(i => $"{EventNames[i]} {_results.Average(r => r.Events[i]):0.0}"))}");
                Log($"NPC(판당): 상인 {_results.Average(r => r.MerchantsMet):0.0} / 모험가 {_results.Average(r => r.WanderersMet):0.0} / " +
                    $"거래상 {_results.Average(r => r.CurseNpcsMet):0.0}(계약 {_results.Average(r => r.CursesTaken):0.0}) / 마석 상인 {_results.Average(r => r.RelicDealersMet):0.0}(유물 {_results.Average(r => r.RelicDraws):0.0}) / 대화 {_results.Average(r => r.NpcTalks):0.0} | " +
                    $"상인 구매 {string.Join(" ", Enumerable.Range(0, 4).Select(i => $"{StockKindNames[i]} {_results.Average(r => r.MerchantBuys[i]):0.0}"))} " +
                    $"(골드 {_results.Average(r => r.GoldSpentMerchant):0})");
                Log($"모험가 의뢰(판당): 수락 {_results.Average(r => r.QuestAccepted):0.0} / 완료 {_results.Average(r => r.QuestCompleted):0.0} | " +
                    $"슬롯 이용권(판당) {_results.Average(r => r.SlotTicketSpins):0.0}판 → 당첨금 {_results.Average(r => r.SlotTicketPayout):0} | " +
                    $"시간지기 노인 보상(판당) {_results.Average(r => r.LobbyQuestGold):0}");
                Log($"최종 스탯: ATK {_results.Average(r => r.FinalAttack):0} / 최대HP {_results.Average(r => r.FinalMaxHealth):0} / " +
                    $"치명 {_results.Average(r => r.FinalCritChance) * 100f:0}% (배율 {_results.Average(r => r.FinalCritMultiplier) * 100f:0}%)");

                Log("");
                Log("--- 스테이지별 (클리어한 판 기준) ---");
                Log("스테이지 | 클리어 | 사망 평균(최소~최대) | 중앙값 | 상위10% | 턴 평균 | 클리어 Lv 평균");
                for (var i = 0; i < StageProgress.MaxStage; i++)
                {
                    var cleared = _results.Where(r => r.StageDeaths[i] >= 0).ToList();
                    if (cleared.Count == 0)
                    {
                        Log($"   {i + 1,2}    |  0/{n}  | -");
                        continue;
                    }
                    var sd = cleared.Select(r => (float)r.StageDeaths[i]).ToList();
                    Log($"   {i + 1,2}    | {cleared.Count,3}/{n} | {sd.Average(),4:0.0} ({sd.Min():0}~{sd.Max():0})" +
                        $"      | {Percentile(sd, 0.5f),4:0} | {Percentile(sd, 0.9f),4:0} | {cleared.Average(r => r.StageTurns[i]),5:0} | Lv{cleared.Average(r => r.StageClearLevel[i]):0.0}");
                }

                Log("");
                Log("--- 일반 방 - 목표: 그 층에 간 판당 일반 방 사망 1~2회 ---");
                Log("스테이지 | 일반 방 사망(그 층에 간 판당) | 첫 시도 마지막 방 끝낼 때 체력(회복 전) 평균 / 하위10% | 첫 시도 방당 받은 피해(최대체력 대비)");
                for (var s = 1; s <= StageProgress.MaxStage; s++)
                {
                    var end = _firstTryEndHp.TryGetValue(s, out var e) ? e : new List<float>();
                    var dmg = _firstTryRoomDamage.TryGetValue(s, out var d) ? d : new List<float>();
                    var roomDeaths = _roomDeathsByStage.TryGetValue(s, out var rd) ? rd : 0;
                    var reachedRuns = _runsReachedStage.TryGetValue(s, out var rr) ? rr.Count : 0;
                    var endText = end.Count > 0 ? $"{end.Average() * 100f,3:0}% / {Percentile(end, 0.1f) * 100f,3:0}% ({end.Count}판)" : "-  (첫 시도에 마지막 방까지 못 감)";
                    var dmgText = dmg.Count > 0 ? $"{dmg.Average() * 100f:0}%" : "-";
                    var deathText = reachedRuns > 0 ? $"{(float)roomDeaths / reachedRuns,4:0.0} ({reachedRuns}판)" : "-";
                    Log($"   {s,2}    | {deathText} | {endText} | {dmgText}");
                }
            }

            Log("");
            Log("--- 레벨업 카드 선택 횟수 (전체 판 합계) ---");
            foreach (var pair in _cardPicks.OrderByDescending(p => p.Value))
                Log($"{pair.Key}: {pair.Value}");

            Debug.Log($"[AutoPlayBot] 종료: {reason} ({n}판)");
            UnityEditor.EditorPrefs.SetBool(EnabledPrefKey, false); // 다음 Play는 평소처럼
            UnityEditor.EditorApplication.isPlaying = false;
        }
    }
}
#endif

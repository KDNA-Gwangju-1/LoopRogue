using UnityEngine;

namespace LoopRogue
{
    /// <summary>지금 도전 중인 스테이지(1~MaxStage) - 보스를 잡아야만 다음 스테이지로 넘어간다
    /// ("스테이지를 10개 만들어서 보스 클리어하면 로비로, 그다음 스테이지로 이동" 요청). 죽는 건
    /// 스테이지 진행에 영향이 없다 - 같은 스테이지 안에서 방1로 리셋될 뿐(레벨/스탯이 유지되는
    /// 것과 같은 원칙, LoopManager.OnPlayerDied 참고). 골드/장비처럼 PlayerPrefs로 영구 저장.</summary>
    public static class StageProgress
    {
        public static int MaxStage => Demo.On ? Demo.LastStage : 10; // 체험판은 5층까지(Demo)
        public const string StageKey = "LoopRogue_CurrentStage";
        public const string AttemptsKey = "LoopRogue_StageAttempts";
        private const string RoomsClearedKey = "LoopRogue_StageRoomsCleared";
        private const string PuzzleRoomsKey = "LoopRogue_StagePuzzleRooms";
        private const string GlitchRoomKey = "LoopRogue_StageGlitchRoom";       // -1 = 아직 안 굴림, 0 = 이 층엔 없음, n = 방 번호
        private const string GlitchClearedKey = "LoopRogue_StageGlitchCleared";
        private const string AltarRoomKey = "LoopRogue_StageAltarRoom";  // 불 꺼진 제단이 있는 방(10-19) - 0 = 아직 안 굴림
        private const string AltarUsedKey = "LoopRogue_StageAltarUsed";

        /// <summary>반복 보상 감소 - 같은 스테이지를 다시 시도할수록 일반 몹/방 클리어 골드·경험치가 이 비율로 줄고
        /// (2번째 90%, 3번째 81%...), RepeatRewardFloor 밑으로는 안 내려간다. 어려운 스테이지에서 수십 번 죽으며
        /// 파밍한 성장으로 다음 스테이지가 공짜가 되던 "쉬운 골짜기"(봇 테스트에서 매번 발생) 대책.
        /// 보스 처치/방 이벤트 보상은 안 줄이고, 다음 스테이지로 가면 초기화된다.</summary>
        public const float RepeatRewardDecay = 0.9f;
        public const float RepeatRewardFloor = 0.5f;

        private static int _attempts;
        private static int _roomsCleared;

        /// <summary>이 층에서 지금까지 깬 일반 방 수(방 1부터 연속) - 시작 방 고르기는 깬 방 바로 다음까지만 열린다
        /// (사용자 결정: "이전 스테이지를 클리어해야 열리게" - 처음 들어간 층은 방 1만, 방 10을 깨면 보스방까지).
        /// 다음 층으로 넘어가면 0. 죽어도 줄지 않는다.</summary>
        public static int RoomsCleared
        {
            get
            {
                EnsureLoaded();
                return _roomsCleared;
            }
        }

        /// <summary>시작 방 고르기에서 고를 수 있는 칸 수(앞에서부터) - 깬 방 수 + 1, 최대 전체 칸 수.</summary>
        public static int UnlockedRoomCount(int roomCount) => Mathf.Clamp(RoomsCleared + 1, 1, roomCount);

        /// <summary>일반 방 roomNumber(1부터)를 깼다 - 처음 깬 방이면 다음 방이 열린다.</summary>
        public static void MarkRoomCleared(int roomNumber)
        {
            EnsureLoaded();
            if (roomNumber <= _roomsCleared)
                return;
            _roomsCleared = roomNumber;
            Prefs.SetInt(RoomsClearedKey, _roomsCleared);
            Prefs.Save();
        }

        /// <summary>이 층에서 이미 퍼즐 확률을 굴린 방(방 번호) - 방마다 처음 들어갈 때 한 번만 굴리고, 죽고 다시 와도 그 방은 전투(사용자 결정).
        /// 죽을수록 방을 더 돌고 퍼즐 보상(카드·영약·골드)을 더 받아 몬스터를 올려도 다시 강해지던 고리를 끊는다
        /// (봇 100판 2026-10-12: 퍼즐 판당 47 -> 83개, 10층 클리어 공격력 579 -> 1547). 처음엔 "퍼즐이 나온 방"만 적었더니
        /// 안 걸린 방은 올 때마다 다시 굴려서 많이 죽으면 결국 거의 모든 방에 한 번씩 나왔다(판당 59개) - 굴린 것 자체를 적는다.
        /// 다음 층으로 가면 비운다.</summary>
        public static bool PuzzleRolled(int roomNumber)
        {
            EnsureLoaded();
            return _puzzleRooms.Contains(roomNumber);
        }

        public static void MarkPuzzleRolled(int roomNumber)
        {
            EnsureLoaded();
            if (!_puzzleRooms.Add(roomNumber))
                return;
            Prefs.SetString(PuzzleRoomsKey, string.Join(",", _puzzleRooms));
            Prefs.Save();
        }

        private static readonly System.Collections.Generic.HashSet<int> _puzzleRooms = new System.Collections.Generic.HashSet<int>();

        private static int _glitchRoom = -1;
        private static bool _glitchCleared;
        private static readonly System.Random GlitchRng = new System.Random();

        /// <summary>이 층의 오류방 번호(GlitchRoom) - 처음 물을 때 chance 확률로 방 2~roomCount 중 하나를 정해 저장(0 = 이 층엔 없음).
        /// 죽고 다시 와도, 껐다 켜도 같은 방. 다음 층으로 가면 다시 굴린다.</summary>
        public static int GlitchRoom(int roomCount, float chance)
        {
            EnsureLoaded();
            if (_glitchRoom >= 0)
                return _glitchRoom;
            _glitchRoom = GlitchRng.NextDouble() < chance ? GlitchRng.Next(2, Mathf.Max(3, roomCount + 1)) : 0;
            Prefs.SetInt(GlitchRoomKey, _glitchRoom);
            Prefs.Save();
            return _glitchRoom;
        }

        /// <summary>이 층의 오류방을 이미 바로잡았는지 - 깬 뒤엔 같은 방도 일반 방.</summary>
        public static bool GlitchCleared
        {
            get
            {
                EnsureLoaded();
                return _glitchCleared;
            }
        }

        public static void MarkGlitchCleared()
        {
            EnsureLoaded();
            _glitchCleared = true;
            Prefs.SetInt(GlitchClearedKey, 1);
            Prefs.Save();
        }

        private static int _altarRoom;
        private static bool _altarUsed;

        /// <summary>이 층의 "불 꺼진 제단" 방 번호(2 ~ roomCount-1) - 처음 물을 때 정해 저장, 다음 층으로 가면 다시 굴린다(층마다 반드시 하나).</summary>
        public static int AltarRoom(int roomCount)
        {
            EnsureLoaded();
            if (_altarRoom > 0)
                return _altarRoom;
            _altarRoom = GlitchRng.Next(2, Mathf.Max(3, roomCount));
            Prefs.SetInt(AltarRoomKey, _altarRoom);
            Prefs.Save();
            return _altarRoom;
        }

        /// <summary>이 층의 제단에 이미 불을 붙였는지(벽화의 방은 층마다 한 번).</summary>
        public static bool AltarUsed
        {
            get
            {
                EnsureLoaded();
                return _altarUsed;
            }
        }

        public static void MarkAltarUsed()
        {
            EnsureLoaded();
            _altarUsed = true;
            Prefs.SetInt(AltarUsedKey, 1);
            Prefs.Save();
        }

        private static bool _loaded;

        /// <summary>저장 초기화(SaveReset) 직후 메모리에 들고 있던 값을 버리고 PlayerPrefs에서 다시 읽는다.</summary>
        public static void Reload()
        {
            _loaded = false;
            EnsureLoaded();
        }
        private static int _stage;

        public static int CurrentStage
        {
            get
            {
                EnsureLoaded();
                return _stage;
            }
        }

        public static void EnsureLoaded()
        {
            if (_loaded)
                return;

            _stage = Prefs.GetInt(StageKey, 1);
            _attempts = Prefs.GetInt(AttemptsKey, 0);
            _roomsCleared = Prefs.GetInt(RoomsClearedKey, 0);
            _glitchRoom = Prefs.GetInt(GlitchRoomKey, -1);
            _glitchCleared = Prefs.GetInt(GlitchClearedKey, 0) == 1;
            _altarRoom = Prefs.GetInt(AltarRoomKey, 0);
            _altarUsed = Prefs.GetInt(AltarUsedKey, 0) == 1;
            _puzzleRooms.Clear();
            foreach (var part in Prefs.GetString(PuzzleRoomsKey, string.Empty).Split(','))
                if (int.TryParse(part, out var room))
                    _puzzleRooms.Add(room);
            _loaded = true;
        }

        /// <summary>MaxStage에서 더 안 올라간다 - 마지막 스테이지 보스를 계속 다시 잡아도 그냥
        /// 그 스테이지가 반복될 뿐(2주 프로토타입 범위 - "진짜 엔딩" 연출은 나중에).</summary>
        public static void AdvanceStage()
        {
            EnsureLoaded();
            SetStage(Mathf.Min(_stage + 1, MaxStage));
        }

        // ---- 층 선택(11-02 사용자) - 10층을 깨고 엔딩에서 "그대로 계속"을 고르면 로비 문에서 1~10층 중 아무 층으로 들어간다.
        // 지금 층(CurrentStage)과 따로 "올라가 본 가장 높은 층"·"10층 보스를 잡았는지"를 남겨 둔다(특성 포인트가 층을 내려가도 안 줄게). ----
        private const string MaxReachedKey = "LoopRogue_MaxStageReached";
        private const string FinalClearedKey = "LoopRogue_FinalBossCleared";

        /// <summary>올라가 본 가장 높은 층(지금 층 이상).</summary>
        public static int MaxStageReached => Mathf.Max(CurrentStage, Prefs.GetInt(MaxReachedKey, 1));

        /// <summary>마지막 층 보스를 잡았는지 - 이번 회차에서(처음으로 돌아가면 지워진다). 로비 층 선택이 열린다.</summary>
        public static bool FinalBossCleared => Prefs.GetInt(FinalClearedKey, 0) != 0;

        public static void MarkFinalBossCleared()
        {
            Prefs.SetInt(FinalClearedKey, 1);
            Prefs.Save();
        }

        /// <summary>테스트 메뉴 - 10층 클리어 표시를 끈다(켜는 건 MarkFinalBossCleared).</summary>
        public static void ClearFinalBossClearedForTest()
        {
            Prefs.DeleteKey(FinalClearedKey);
            Prefs.Save();
        }

        /// <summary>로비 층 선택 - 다른 층이면 그 층 처음부터(방 진행·시도 수 초기화), 같은 층이면 그대로.</summary>
        /// <summary>무한 모드 10층 위 - 층 번호(10)는 그대로 두고 퍼즐 굴린 방·오류방·제단 같은 층 기록만 새로.</summary>
        public static void ResetStageRecordsForEndless()
        {
            EnsureLoaded();
            SetStage(_stage);
        }

        public static void SelectStage(int stage)
        {
            EnsureLoaded();
            stage = Mathf.Clamp(stage, 1, MaxStage);
            if (stage != _stage)
                SetStage(stage);
        }

        private static void SetStage(int stage)
        {
            _stage = stage;
            Prefs.SetInt(MaxReachedKey, Mathf.Max(Prefs.GetInt(MaxReachedKey, 1), stage));
            _attempts = 0;
            Prefs.DeleteKey(StageDeathsKey); // 되풀이의 각인 - 층마다 새로
            _roomsCleared = 0;
            _puzzleRooms.Clear();
            Prefs.SetInt(StageKey, _stage);
            Prefs.SetInt(AttemptsKey, _attempts);
            Prefs.SetInt(RoomsClearedKey, _roomsCleared);
            Prefs.DeleteKey(PuzzleRoomsKey);
            _glitchRoom = -1;
            _glitchCleared = false;
            Prefs.DeleteKey(GlitchRoomKey);
            Prefs.DeleteKey(GlitchClearedKey);
            _altarRoom = 0;
            _altarUsed = false;
            Prefs.DeleteKey(AltarRoomKey);
            Prefs.DeleteKey(AltarUsedKey);
            Prefs.Save();
        }

        /// <summary>지금 스테이지를 몇 번째 시도 중인지(1부터). 로비를 오가도, Play를 껐다 켜도 유지된다.</summary>
        public static int AttemptsThisStage
        {
            get
            {
                EnsureLoaded();
                return Mathf.Max(1, _attempts);
            }
        }

        private const string StageDeathsKey = "LoopRogue_StageDeaths";

        /// <summary>지금 층에서 죽은 횟수(유물 "윤회의 염주") - 다음 층으로 가면 0.</summary>
        public static int DeathsThisStage => Prefs.GetInt(StageDeathsKey, 0);

        public static void AddStageDeath() => Prefs.SetInt(StageDeathsKey, DeathsThisStage + 1);

        /// <summary>새 시도 시작(Main 입장 또는 사망 후 방1부터 재시작) - LoopManager가 부른다.</summary>
        public static void BeginAttempt()
        {
            EnsureLoaded();
            _attempts++;
            Prefs.SetInt(AttemptsKey, _attempts);
            Prefs.Save();
        }

        /// <summary>이번 시도의 일반 몹/방 클리어 보상 배율.</summary>
        public static float RepeatRewardMultiplier =>
            Mathf.Max(RepeatRewardFloor, Mathf.Pow(RepeatRewardDecay, AttemptsThisStage - 1));
    }
}

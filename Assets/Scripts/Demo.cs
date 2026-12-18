namespace LoopRogue
{
    /// <summary>12-04 체험판(사용자 "스토리 없는 1~5층까지만, 무한 모드도 빼고") - 빌드 메뉴 "체험판 빌드"가 LOOPROGUE_DEMO를 켜고 만든다.
    /// 켜지면: 마지막 층 = 5층(StageProgress.MaxStage) → 엔딩 대신 체험판 끝 안내, 타이틀에 무한 모드 버튼 없음, 노인의 세계관 이야기·기억의 조각·
    /// 사망 횟수 대사 없음, 벽화의 방(제단) 없음, 업적 없음, 타이틀에 "체험판" 표시. 에디터에선 메뉴 "체험판 모드로 시험"으로 켜 볼 수 있다.</summary>
    public static class Demo
    {
        public const int LastStage = 3; // 12-18 사용자 "체험판 3층까지만" (12-04 처음엔 5층)

#if LOOPROGUE_DEMO
        public static bool On => true;
#elif UNITY_EDITOR
        public const string EditorTestKey = "LoopRogue_DemoTest";
        private static readonly bool EditorTest = UnityEditor.EditorPrefs.GetBool(EditorTestKey, false); // 메뉴로 바꾸면 스크립트를 다시 읽어서 새 값
        public static bool On => EditorTest;
#else
        public static bool On => false;
#endif
    }
}

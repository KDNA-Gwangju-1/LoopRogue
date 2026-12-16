using UnityEditor;
using UnityEngine;

namespace LoopRogue.EditorTools
{
    /// <summary>12-09 스토리 장면 미리보기 - Play 중이면 어느 씬에서든(대화창이 없으면 만들어서) 장면 하나를 바로 튼다. "봤다" 기록은 안 바뀐다.
    /// Enter·Space·1·클릭으로 넘기고 Esc로 닫는다. 「본 기록 지우기」는 지금 슬롯의 기록을 지워서 실제 발동 시점에 다시 나오게 한다.</summary>
    public static class StoryMenu
    {
        private const string Root = "LoopRogue/스토리 보기 (Play 중)/";

        [MenuItem(Root + "S00 프롤로그 · 문 앞")] private static void S00() => Show("S00");
        [MenuItem(Root + "S01 기억 0 · 약속")] private static void S01() => Show("S01");
        [MenuItem(Root + "S1 1층 · 소식")] private static void S1() => Show("S1");
        [MenuItem(Root + "S2 2층 · 잿더미")] private static void S2() => Show("S2");
        [MenuItem(Root + "S3 3층 · 장례")] private static void S3() => Show("S3");
        [MenuItem(Root + "M1 막간 · 또 왔구먼")] private static void M1() => Show("M1");
        [MenuItem(Root + "S4 4층 · 탓")] private static void S4() => Show("S4");
        [MenuItem(Root + "S5 5층 · 헛된 길")] private static void S5() => Show("S5");
        [MenuItem(Root + "M2 막간 · 잊지 못하는 자")] private static void M2() => Show("M2");
        [MenuItem(Root + "M2F 막간 · 검 조각")] private static void M2F() => Show("M2F");
        [MenuItem(Root + "S6 6층 · 하루")] private static void S6() => Show("S6");
        [MenuItem(Root + "S7 7층 · 한 걸음")] private static void S7() => Show("S7");
        [MenuItem(Root + "S8 8층 · 입장")] private static void S8() => Show("S8");
        [MenuItem(Root + "S9 9층 · 몇 번째")] private static void S9() => Show("S9");


        /// <summary>전부 순서대로 이어서 - 한 장면이 끝나면(Esc로 건너뛰어도) 다음 장면.</summary>
        [MenuItem(Root + "전부 이어서 보기", false, 100)]
        private static void ShowAll()
        {
            if (EnsurePlaying())
                ShowFrom(0);
        }

        [MenuItem("LoopRogue/스토리: 본 기록 지우기 (지금 슬롯)")]
        private static void ForgetSeen()
        {
            StoryPlayer.ForgetAllSeen();
            Debug.Log("[스토리] 본 기록을 지웠다 - 각 장면이 원래 발동 시점에 다시 나온다");
        }

        /// <summary>Play 중이 아니면 안내 창을 띄우고 false.</summary>
        private static bool EnsurePlaying()
        {
            if (EditorApplication.isPlaying)
                return true;
            EditorUtility.DisplayDialog("스토리 보기", "Play 버튼을 먼저 누른 뒤 다시 골라 주세요.\n(타이틀·로비·던전 어디서든 볼 수 있어요)", "확인");
            return false;
        }

        private static void Show(string id)
        {
            if (!EnsurePlaying())
                return;
            if (!StoryPlayer.Preview(id, () => Debug.Log($"[스토리] {id} 끝")))
                Debug.LogWarning($"[스토리] {id} 장면을 찾지 못했다");
        }

        private static void ShowFrom(int index)
        {
            if (index >= StoryScenes.All.Length)
            {
                Debug.Log("[스토리] 전부 봤다");
                return;
            }
            var id = StoryScenes.All[index].Id;
            if (!StoryPlayer.Preview(id, () => ShowFrom(index + 1)))
                ShowFrom(index + 1);
        }
    }
}

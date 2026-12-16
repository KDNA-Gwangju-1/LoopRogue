using System.IO;
using System.Linq;
using UnityEditor;

namespace LoopRogue.EditorTools
{
    /// <summary>12-03 렉 점검 - Resources/Effects·EffectsHQ 폴더 이름 목록을 Resources/EffectNames.txt 로 써 둔다.
    /// 게임(AssetWarmup)은 실행 중에 폴더를 훑을 수 없어서, 이 목록으로 지금 무기 등급 이펙트를 골라 미리 읽는다.
    /// 이펙트 폴더가 바뀌면(그림 추가·삭제) 저절로 다시 쓴다. 내용이 같으면 파일을 건드리지 않는다.</summary>
    public class EffectNamesWriter : AssetPostprocessor
    {
        private const string Output = "Assets/Resources/EffectNames.txt";

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (imported.Concat(deleted).Concat(moved).Concat(movedFrom).Any(IsEffectPath))
                Write();
        }

        private static bool IsEffectPath(string p) =>
            p.StartsWith("Assets/Resources/Effects/") || p.StartsWith("Assets/Resources/EffectsHQ/");

        [MenuItem("LoopRogue/이펙트 이름 목록 다시 쓰기 (EffectNames.txt)")]
        public static void Write()
        {
            var names = new[] { "Assets/Resources/Effects", "Assets/Resources/EffectsHQ" }
                .Where(Directory.Exists)
                .SelectMany(Directory.GetDirectories)
                .Select(Path.GetFileName)
                .Distinct()
                .OrderBy(n => n, System.StringComparer.Ordinal);
            var text = string.Join("\n", names) + "\n";
            if (File.Exists(Output) && File.ReadAllText(Output).Replace("\r\n", "\n") == text) // git이 CRLF로 바꿔 꺼내도 같은 내용이면 그대로
                return;
            File.WriteAllText(Output, text);
            AssetDatabase.ImportAsset(Output);
        }
    }
}

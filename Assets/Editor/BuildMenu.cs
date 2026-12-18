using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace LoopRogue.EditorTools
{
    /// <summary>윈도우 64비트 빌드 - 빌드 설정에 켜진 씬(타이틀·로비·메인) 그대로 사용자 폴더 아래 LoopRogue_Build(OutputDir)에 LoopRogue.exe로.
    /// 에디터 메뉴로도, 에디터를 끈 상태의 배치 모드(-executeMethod LoopRogue.EditorTools.BuildMenu.BuildWindows)로도 쓴다.</summary>
    public static class BuildMenu
    {
        public static readonly string OutputDir = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile).Replace('\\', '/') + "/LoopRogue_Build";

        [MenuItem("LoopRogue/윈도우 빌드 (LoopRogue_Build 폴더)")]
        public static void BuildWindows()
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = OutputDir + "/LoopRogue.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            Debug.Log($"[BuildMenu] {summary.result} - {summary.outputPath} ({summary.totalSize / (1024 * 1024)}MB, {summary.totalTime.TotalSeconds:0}초, 에러 {summary.totalErrors})");
            if (Application.isBatchMode)
                EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }

    /// <summary>12-04 체험판 빌드 - 1~5층, 스토리·무한 모드 없음(LOOPROGUE_DEMO, Demo.cs). 사용자 폴더 아래 LoopRogue_Demo에 "LoopRogue Demo.exe".
    /// 빌드 동안만 제품 이름을 "LoopRogue Demo"로 바꿔 저장(레지스트리)이 정식 빌드와 섞이지 않게 한다(새 빌드마다 저장을 지우므로 섞이면 서로 날린다).</summary>
    public static class DemoBuildMenu
    {
        public static readonly string OutputDir = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile).Replace('\\', '/') + "/LoopRogue_Demo";
        private const string EditorTestKey = "LoopRogue_DemoTest"; // Demo.cs와 같은 키

        [MenuItem("LoopRogue/체험판 빌드 (LoopRogue_Demo 폴더)")]
        public static void BuildDemo()
        {
            var oldName = PlayerSettings.productName;
            var standalone = UnityEditor.Build.NamedBuildTarget.Standalone;
            var oldBackend = PlayerSettings.GetScriptingBackend(standalone);
            try
            {
                PlayerSettings.productName = "LoopRogue Demo";
                PlayerSettings.SetScriptingBackend(standalone, ScriptingImplementation.Mono2x); // 이 PC엔 IL2CPP용 C++ 도구(Windows SDK)가 없다 - 정식 빌드(LoopRogue_Build)도 Mono
                var options = new BuildPlayerOptions
                {
                    scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                    locationPathName = OutputDir + "/LoopRogue Demo.exe",
                    target = BuildTarget.StandaloneWindows64,
                    // 12-18 사용자 "압축 켜고 다시 빌드": 도트 그림은 압축 없음(Point)이라 빌드가 1.6GB - 그림은 그대로 두고 빌드 데이터만 무손실(LZ4HC)로 압축
                    options = BuildOptions.CompressWithLz4HC,
                    extraScriptingDefines = new[] { "LOOPROGUE_DEMO" },
                };
                var summary = BuildPipeline.BuildPlayer(options).summary;
                Debug.Log($"[DemoBuild] {summary.result} - {summary.outputPath} ({summary.totalSize / (1024 * 1024)}MB, {summary.totalTime.TotalSeconds:0}초, 에러 {summary.totalErrors})");
                if (Application.isBatchMode)
                    EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
            }
            finally
            {
                PlayerSettings.productName = oldName;
                PlayerSettings.SetScriptingBackend(standalone, oldBackend);
                AssetDatabase.SaveAssets(); // 빌드 중 저장된 체험판 이름·Mono가 ProjectSettings.asset에 남지 않게
            }
        }

        /// <summary>에디터에서 체험판처럼 돌려 보기(켜고 끌 때 스크립트를 다시 읽는다).</summary>
        [MenuItem("LoopRogue/체험판 모드로 시험 (에디터)")]
        public static void ToggleEditorTest()
        {
            EditorPrefs.SetBool(EditorTestKey, !EditorPrefs.GetBool(EditorTestKey, false));
            EditorUtility.RequestScriptReload();
        }

        [MenuItem("LoopRogue/체험판 모드로 시험 (에디터)", true)]
        public static bool ToggleEditorTestValidate()
        {
            Menu.SetChecked("LoopRogue/체험판 모드로 시험 (에디터)", EditorPrefs.GetBool(EditorTestKey, false));
            return !EditorApplication.isPlaying;
        }
    }

    /// <summary>모든 빌드(메뉴·빌드 설정 창 둘 다) 직전에 Resources/BuildStamp.txt에 빌드 시각을 적는다 - 실행 파일이 새 빌드인지 알아보고
    /// 저장을 초기화하는 데(SaveReset.ResetOnNewBuild)와 플레이 기록의 빌드 표시(Playtest.BuildLabel)에 쓴다. 파일은 .gitignore.</summary>
    public class BuildStampWriter : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            const string path = "Assets/Resources/BuildStamp.txt";
            System.IO.File.WriteAllText(path, System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }
    }
}

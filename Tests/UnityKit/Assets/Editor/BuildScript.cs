using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OddAcre.KitGame.Editor
{
    /// <summary>Builds the Windows player. NetWatchr calls these by name.</summary>
    public static class BuildScript
    {
        private const string Output = "Build/Win64";
        private const string Scene = "Assets/Game/Empty.unity";

        /// <summary>Run once after a fresh clone: TextMesh Pro's own font and shader, which aren't ours to keep in this repository.</summary>
        public static void ImportFont()
        {
            AssetDatabase.importPackageCompleted += _ => EditorApplication.Exit(0);
            AssetDatabase.importPackageFailed += (_, why) =>
            {
                Debug.LogError(why);
                EditorApplication.Exit(1);
            };
            AssetDatabase.ImportPackage("Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage", false);
        }

        public static void PerformBuild() => Build(BuildOptions.None);

        public static void PerformDevelopmentBuild() => Build(BuildOptions.Development);

        private static void Build(BuildOptions options)
        {
            if (!File.Exists(Scene))
            {
                EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects), Scene);
            }
            if (Directory.Exists(Output))
            {
                Directory.Delete(Output, true);
            }
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { Scene },
                locationPathName = Path.Combine(Output, PlayerSettings.productName + ".exe"),
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = options,
            });
            bool built = report.summary.result == BuildResult.Succeeded;
            Debug.Log(built ? "Build succeeded: " + report.summary.outputPath : "Build " + report.summary.result);
            EditorApplication.Exit(built ? 0 : 1);
        }
    }
}

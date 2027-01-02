using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OddAcre.KitGame.Editor
{
    /// <summary>Every kind of build a game has. NetWatchr calls these by name.</summary>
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

        public static void PerformBuild() => Build(Output, BuildOptions.None);

        public static void PerformDevelopmentBuild() => Build(Output, BuildOptions.Development);

        public static void PerformLinuxServerBuild() => Build("Build/LinuxServer", BuildOptions.Development, BuildTarget.StandaloneLinux64, StandaloneBuildSubtarget.Server);

        public static void PerformReleaseLinuxServerBuild() => Build(Output + "/LinuxServer", BuildOptions.None, BuildTarget.StandaloneLinux64, StandaloneBuildSubtarget.Server);

        public static void PerformLinuxClientBuild() => Build("Build/LinuxClient", BuildOptions.Development, BuildTarget.StandaloneLinux64);

        public static void PerformIl2CppBuild()
        {
            ScriptingImplementation before = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
            try
            {
                Build("Build/Win64-IL2CPP", BuildOptions.None);
            }
            finally
            {
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, before);
            }
        }

        private static void Build(string output, BuildOptions options, BuildTarget target = BuildTarget.StandaloneWindows64,
            StandaloneBuildSubtarget subtarget = StandaloneBuildSubtarget.Player)
        {
            if (!File.Exists(Scene))
            {
                EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects), Scene);
            }
            if (Directory.Exists(output))
            {
                Directory.Delete(output, true);
            }
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { Scene },
                locationPathName = Path.Combine(output, PlayerSettings.productName + (target == BuildTarget.StandaloneLinux64 ? ".x86_64" : ".exe")),
                target = target,
                subtarget = (int)subtarget,
                targetGroup = BuildTargetGroup.Standalone,
                options = options,
            });
            bool built = report.summary.result == BuildResult.Succeeded;
            Debug.Log(built ? "Build succeeded: " + report.summary.outputPath : "Build " + report.summary.result);
            EditorApplication.Exit(built ? 0 : 1);
        }
    }
}

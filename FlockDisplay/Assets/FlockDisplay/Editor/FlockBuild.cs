using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FlockDisplay.EditorTools
{
    /// <summary>Builds the Windows player into Builds/ next to Assets/ and copies the launcher beside it.</summary>
    public static class FlockBuild
    {
        const string ScenePath = "Assets/FlockDisplay/Scenes/Flock.unity";

        [MenuItem("Flock Display/Build Player")]
        public static void BuildRelease() => Build(false);

        [MenuItem("Flock Display/Build Development Player")]
        public static void BuildDevelopment() => Build(true);

        public static string Build(bool development)
        {
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.resizableWindow = false;
            PlayerSettings.forceSingleInstance = true;
            PlayerSettings.SplashScreen.show = false;

            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds",
                development ? "FlockDisplay-Dev" : "FlockDisplay"));
            Directory.CreateDirectory(folder);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = Path.Combine(folder, "FlockDisplay.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = development
                    ? BuildOptions.Development | BuildOptions.ConnectWithProfiler
                    : BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
            {
                Debug.LogError($"Flock Display: build {summary.result}, {summary.totalErrors} errors.");
                return "failed: " + summary.result;
            }

            string launcher = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Launcher", "run.bat"));
            File.Copy(launcher, Path.Combine(folder, "run.bat"), true);

            Debug.Log($"Flock Display: built {summary.outputPath} ({summary.totalSize / (1024 * 1024)} MB) in {summary.totalTime}.");
            return summary.outputPath;
        }
    }
}

using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FlockDisplay.EditorTools
{
    /// <summary>Builds the Windows or Linux player into Builds/ next to Assets/ and copies the launcher beside it.</summary>
    public static class FlockBuild
    {
        const string ScenePath = "Assets/FlockDisplay/Scenes/Flock.unity";

        [MenuItem("Flock Display/Build Player")]
        public static void BuildRelease() => Build(false);

        [MenuItem("Flock Display/Build Development Player")]
        public static void BuildDevelopment() => Build(true);

        [MenuItem("Flock Display/Build Linux Player")]
        public static void BuildLinuxRelease() => Build(false, BuildTarget.StandaloneLinux64);

        public static string Build(bool development) => Build(development, BuildTarget.StandaloneWindows64);

        public static string Build(bool development, BuildTarget target)
        {
            bool linux = target == BuildTarget.StandaloneLinux64;
            if (linux)
            {
                // HDRP refuses to build while OpenGL is in the list, and the automatic Linux list includes it.
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                PlayerSettings.SetGraphicsAPIs(target, new[] { UnityEngine.Rendering.GraphicsDeviceType.Vulkan });
            }

            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.resizableWindow = false;
            PlayerSettings.forceSingleInstance = true;
            PlayerSettings.SplashScreen.show = false;

            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds",
                (linux ? "FlockDisplay-Linux" : "FlockDisplay") + (development ? "-Dev" : "")));
            Directory.CreateDirectory(folder);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = Path.Combine(folder, linux ? "FlockDisplay.x86_64" : "FlockDisplay.exe"),
                target = target,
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

            string launcherName = linux ? "run.sh" : "run.bat";
            string launcher = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Launcher", launcherName));
            File.Copy(launcher, Path.Combine(folder, launcherName), true);

            Debug.Log($"Flock Display: built {summary.outputPath} ({summary.totalSize / (1024 * 1024)} MB) in {summary.totalTime}.");
            return summary.outputPath;
        }
    }
}

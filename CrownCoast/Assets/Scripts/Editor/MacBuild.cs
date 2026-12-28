using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Redline.EditorTools
{
    /// <summary>Builds the CrownCoast scene for macOS into REDLINE/Builds (ignored by Git). No settings are changed.</summary>
    public static class MacBuild
    {
        [MenuItem("REDLINE/Build macOS (Development)")]
        public static void Development() => Build(BuildOptions.Development);

        /// <summary>Recompiles everything, including shader variants.</summary>
        [MenuItem("REDLINE/Build macOS (Development, Clean)")]
        public static void DevelopmentClean() => Build(BuildOptions.Development | BuildOptions.CleanBuildCache);

        static void Build(BuildOptions options)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Builds/CrownCoast.app"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            EventBuilder.CopyCredits();   // the menu shows the current credits
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { CrownCoastGenerator.ScenePath },
                locationPathName = path,
                target = BuildTarget.StandaloneOSX,
                options = options,
            });
            Debug.Log($"[MacBuild] {report.summary.result}: {report.summary.totalErrors} errors, {path}");
        }
    }
}

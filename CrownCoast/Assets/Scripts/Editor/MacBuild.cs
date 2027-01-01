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

        /// <summary>The build players get: no development tools from the engine, everything recompiled.</summary>
        [MenuItem("REDLINE/Build macOS (Release, Clean)")]
        public static void Release() => Build(BuildOptions.CleanBuildCache);

        static void Build(BuildOptions options)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Builds/CrownCoast.app"));
            // Batch builds may send the app somewhere else: -redlineBuild path
            string[] args = System.Environment.GetCommandLineArgs();
            int other = System.Array.IndexOf(args, "-redlineBuild");
            if (other >= 0 && other + 1 < args.Length) path = args[other + 1];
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

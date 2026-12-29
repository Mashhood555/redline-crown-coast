using Redline.Events;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>Enters Play Mode and adds the police and drift test runner for that session only.</summary>
    [InitializeOnLoad]
    public static class ActivityTestMenu
    {
        const string Flag = "Redline.ActivityRun";
        /// <summary>Set to run only some sections ("drift", "chase" ...); the report then goes to police_tests_part.txt.</summary>
        public const string Sections = "Redline.ActivitySections";

        static ActivityTestMenu() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        [MenuItem("REDLINE/Run Police and Drift Tests")]
        public static void Test() => Start(SessionState.GetString(Sections, ""));

        [MenuItem("REDLINE/Measure Drift Scores")]
        public static void Measure() => Start("measure");

        static void Start(string mode)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[ActivityTests] Stop Play Mode first."); return; }
            if (SceneManager.GetActiveScene().path != CrownCoastGenerator.ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(CrownCoastGenerator.ScenePath, OpenSceneMode.Single);
            }
            SessionState.EraseString(Sections);
            SessionState.SetString(Flag, "run:" + mode);
            EditorApplication.isPlaying = true;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            string mode = SessionState.GetString(Flag, "");
            if (change != PlayModeStateChange.EnteredPlayMode || mode.Length == 0) return;
            SessionState.EraseString(Flag);
            EventManager events = null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                if (events == null) events = root.GetComponentInChildren<EventManager>();
            CameraTestMenu.SkipMenu();
            CameraTestMenu.UseTemporarySave(events);
            new GameObject("ActivityTestRunner").AddComponent<ActivityTestRunner>().Begin(mode.Substring(4));
        }
    }
}

using Redline.Events;
using Redline.Racing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>Enters Play Mode and adds the race test runner for that session only.</summary>
    [InitializeOnLoad]
    public static class RaceTestMenu
    {
        const string Flag = "Redline.RaceRun";
        /// <summary>Set to run only some sections ("ai", "race elim" ...); the report then goes to race_tests_part.txt.</summary>
        public const string Sections = "Redline.RaceSections";

        static RaceTestMenu() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        [MenuItem("REDLINE/Run Race Tests")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[RaceTests] Stop Play Mode first."); return; }
            if (SceneManager.GetActiveScene().path != CrownCoastGenerator.ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(CrownCoastGenerator.ScenePath, OpenSceneMode.Single);
            }
            SessionState.SetBool(Flag, true);
            EditorApplication.isPlaying = true;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Flag, false)) return;
            SessionState.EraseBool(Flag);
            string sections = SessionState.GetString(Sections, "");
            SessionState.EraseString(Sections);
            RaceManager races = null;
            EventManager events = null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (races == null) races = root.GetComponentInChildren<RaceManager>();
                if (events == null) events = root.GetComponentInChildren<EventManager>();
            }
            if (races == null || events == null)
            {
                Debug.LogError("[RaceTests] Run REDLINE/Build Races first.");
                EditorApplication.isPlaying = false;
                return;
            }
            CameraTestMenu.SkipMenu();
            CameraTestMenu.UseTemporarySave(events);
            new GameObject("RaceTestRunner").AddComponent<RaceTestRunner>().Begin(races, sections);
        }
    }
}

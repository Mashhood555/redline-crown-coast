using Redline.Events;
using Redline.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>Enters Play Mode and adds the event test runner for that session only.</summary>
    [InitializeOnLoad]
    public static class EventTestMenu
    {
        const string Flag = "Redline.EventRun";

        static EventTestMenu() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        [MenuItem("REDLINE/Run Event Tests")]
        public static void Test() => Start("test");

        [MenuItem("REDLINE/Measure Event Targets")]
        public static void Measure() => Start("measure");

        static void Start(string mode)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[EventTests] Stop Play Mode first."); return; }
            if (SceneManager.GetActiveScene().path != CrownCoastGenerator.ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(CrownCoastGenerator.ScenePath, OpenSceneMode.Single);
            }
            SessionState.SetString(Flag, mode);
            EditorApplication.isPlaying = true;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            string mode = SessionState.GetString(Flag, "");
            if (change != PlayModeStateChange.EnteredPlayMode || mode.Length == 0) return;
            SessionState.EraseString(Flag);
            EventManager manager = null;
            Hud hud = null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (manager == null) manager = root.GetComponentInChildren<EventManager>();
                if (hud == null) hud = root.GetComponentInChildren<Hud>();
            }
            if (manager == null || hud == null)
            {
                Debug.LogError("[EventTests] Run REDLINE/Build Events first.");
                EditorApplication.isPlaying = false;
                return;
            }
            CameraTestMenu.SkipMenu();
            new GameObject("EventTestRunner").AddComponent<EventTestRunner>().Begin(manager, hud, mode == "measure");
        }
    }
}

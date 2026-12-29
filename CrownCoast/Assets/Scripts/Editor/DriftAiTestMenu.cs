using Redline.Events;
using Redline.Racing;
using Redline.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>REDLINE/Run Drift AI Tests: enters Play Mode and adds the runner for one section.</summary>
    [InitializeOnLoad]
    public static class DriftAiTestMenu
    {
        const string Flag = "Redline.DriftAiRun";

        static DriftAiTestMenu() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        [MenuItem("REDLINE/Run Drift AI Tests/Before training")]
        public static void Before() => Start("solo untrained hard 4");

        /// <summary>At normal speed: the check that the trained result holds.</summary>
        [MenuItem("REDLINE/Run Drift AI Tests/After training (normal speed)")]
        public static void After() => Start("solo trained hard 1");

        [MenuItem("REDLINE/Run Drift AI Tests/After training, Normal difficulty")]
        public static void Normal() => Start("solo trained normal 4");

        [MenuItem("REDLINE/Run Drift AI Tests/After training, Easy difficulty")]
        public static void Easy() => Start("solo trained easy 4");

        [MenuItem("REDLINE/Run Drift AI Tests/Full events")]
        public static void Events() => Start("events");

        [MenuItem("REDLINE/Run Drift AI Tests/Screenshots")]
        public static void Shots() => Start("shots");

        [MenuItem("REDLINE/Run Drift AI Tests/Frame rate")]
        public static void Fps() => Start("fps");

        static void Start(string section)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[DriftAiTests] Stop Play Mode first."); return; }
            if (SceneManager.GetActiveScene().path != CrownCoastGenerator.ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(CrownCoastGenerator.ScenePath, OpenSceneMode.Single);
            }
            SessionState.SetString(Flag, section);
            EditorApplication.isPlaying = true;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            string section = SessionState.GetString(Flag, "");
            if (change != PlayModeStateChange.EnteredPlayMode || section.Length == 0) return;
            SessionState.EraseString(Flag);
            DriftEventManager drift = null;
            EventManager events = null;
            RaceManager races = null;
            GameMenu menu = null;
            Hud hud = null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (drift == null) drift = root.GetComponentInChildren<DriftEventManager>();
                if (events == null) events = root.GetComponentInChildren<EventManager>();
                if (races == null) races = root.GetComponentInChildren<RaceManager>();
                if (menu == null) menu = root.GetComponentInChildren<GameMenu>();
                if (hud == null) hud = root.GetComponentInChildren<Hud>();
            }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DriftSetup.PrefabPath);
            CameraTestMenu.SkipMenu();
            CameraTestMenu.UseTemporarySave(events);
            new GameObject("DriftAiTestRunner").AddComponent<DriftAiTestRunner>()
                .Begin(section, drift, events, races, menu, hud, prefab.GetComponent<RivalCar>());
        }
    }
}

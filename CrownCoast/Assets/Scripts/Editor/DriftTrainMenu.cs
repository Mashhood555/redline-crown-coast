using Redline.Events;
using Redline.Racing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>REDLINE/Train Drift Rivals: enters Play Mode and adds the trainer for that session only.</summary>
    [InitializeOnLoad]
    public static class DriftTrainMenu
    {
        const string Flag = "Redline.DriftTraining";

        static DriftTrainMenu() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        [MenuItem("REDLINE/Train Drift Rivals")]
        public static void Train()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[DriftTrainer] Stop Play Mode first."); return; }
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
            DriftEventManager drift = null;
            EventManager events = null;
            RaceManager races = null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (drift == null) drift = root.GetComponentInChildren<DriftEventManager>();
                if (events == null) events = root.GetComponentInChildren<EventManager>();
                if (races == null) races = root.GetComponentInChildren<RaceManager>();
            }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DriftSetup.PrefabPath);
            if (drift == null || events == null || races == null || prefab == null)
            {
                Debug.LogError("[DriftTrainer] Run REDLINE/Build Drift Cars first.");
                EditorApplication.isPlaying = false;
                return;
            }
            CameraTestMenu.SkipMenu();
            CameraTestMenu.UseTemporarySave(events);
            new GameObject("DriftTrainer").AddComponent<DriftTrainer>()
                .Begin(drift, events, races, prefab.GetComponent<RivalCar>(), events.Car);
        }
    }
}

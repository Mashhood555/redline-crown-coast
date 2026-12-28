using Redline.Events;
using Redline.Vehicle;
using Redline.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>REDLINE/Run Camera Tests: enters Play Mode and adds the chase camera checks for that session only.</summary>
    [InitializeOnLoad]
    public static class CameraTestMenu
    {
        const string Flag = "Redline.RunCameraTests";

        static CameraTestMenu() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        [MenuItem("REDLINE/Run Camera Tests")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[CameraTests] Stop Play Mode first."); return; }
            if (SceneManager.GetActiveScene().path != CrownCoastGenerator.ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(CrownCoastGenerator.ScenePath, OpenSceneMode.Single);
            }
            SessionState.SetBool(Flag, true);
            EditorApplication.isPlaying = true;
        }

        /// <summary>The automated runs drive straight away instead of waiting on the main menu.</summary>
        public static void SkipMenu()
        {
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (GameMenu menu in root.GetComponentsInChildren<GameMenu>())
                    menu.Drive();
        }

        /// <summary>Test drives pass through the speed traps, which must not touch the player's records.</summary>
        public static void UseTemporarySave(EventManager events)
        {
            string path = System.IO.Path.Combine(Application.temporaryCachePath, "redline_test_drive.json");
            System.IO.File.Delete(path);
            events.UseRecords(path);
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Flag, false)) return;
            SessionState.EraseBool(Flag);
            VehicleController vehicle = null;
            VehicleCamera camera = null;
            EventManager events = null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (vehicle == null) vehicle = root.GetComponentInChildren<VehicleController>();
                if (camera == null) camera = root.GetComponentInChildren<VehicleCamera>();
                if (events == null) events = root.GetComponentInChildren<EventManager>();
            }
            if (vehicle == null || camera == null || events == null)
            {
                Debug.LogError("[CameraTests] Car, camera or events missing.");
                EditorApplication.isPlaying = false;
                return;
            }
            SkipMenu();
            UseTemporarySave(events);
            new GameObject("CameraTestRunner").AddComponent<CameraTestRunner>().Begin(vehicle, camera, events.Map);
        }
    }
}

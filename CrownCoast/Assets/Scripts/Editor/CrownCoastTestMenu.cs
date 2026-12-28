using Redline.Vehicle;
using Redline.World;
using Redline.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>REDLINE/Run World Tests: enters Play Mode and adds the runner for that session only.</summary>
    [InitializeOnLoad]
    public static class CrownCoastTestMenu
    {
        const string Flag = "Redline.RunWorldTests";

        static CrownCoastTestMenu() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        [MenuItem("REDLINE/Run World Tests")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[WorldTests] Stop Play Mode first.");
                return;
            }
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

            VehicleController vehicle = null;
            VehicleCamera camera = null;
            FallRecovery recovery = null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (vehicle == null) vehicle = root.GetComponentInChildren<VehicleController>();
                if (camera == null) camera = root.GetComponentInChildren<VehicleCamera>();
                if (recovery == null) recovery = root.GetComponentInChildren<FallRecovery>();
            }
            if (vehicle == null || camera == null || recovery == null)
            {
                Debug.LogError("[WorldTests] Car, camera or FallRecovery missing. Run REDLINE/Build Crown Coast first.");
                EditorApplication.isPlaying = false;
                return;
            }
            CameraTestMenu.SkipMenu();
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (Redline.Events.EventManager events in root.GetComponentsInChildren<Redline.Events.EventManager>())
                    CameraTestMenu.UseTemporarySave(events);
            new GameObject("WorldTestRunner").AddComponent<WorldTestRunner>().Begin(vehicle, camera, recovery);
        }
    }
}

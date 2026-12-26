using Redline.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>
    /// REDLINE/Run Vehicle Tests: enters Play Mode and adds the runner for that session only.
    /// The runner is created at runtime, so nothing is ever saved into the scene.
    /// </summary>
    [InitializeOnLoad]
    public static class VehicleTestMenu
    {
        const string Flag = "Redline.RunVehicleTests";
        const string ScenePath = "Assets/Scenes/VehicleTest.unity";

        static VehicleTestMenu() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        [MenuItem("REDLINE/Run Vehicle Tests")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[VehicleTests] Stop Play Mode first.");
                return;
            }
            if (SceneManager.GetActiveScene().path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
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
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (vehicle == null) vehicle = root.GetComponentInChildren<VehicleController>();
                if (camera == null) camera = root.GetComponentInChildren<VehicleCamera>();
            }
            if (vehicle == null || camera == null)
            {
                Debug.LogError("[VehicleTests] VehicleController or VehicleCamera missing from the scene.");
                EditorApplication.isPlaying = false;
                return;
            }
            var go = new GameObject("VehicleTestRunner");
            go.AddComponent<VehicleTestRunner>().Begin(vehicle, camera);
        }
    }
}

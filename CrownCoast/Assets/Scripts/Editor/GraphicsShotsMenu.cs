using System.IO;
using Redline.Dev;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>Enters Play Mode and captures the ten graphics viewpoints into SourceAssets/Exports/gfx.</summary>
    [InitializeOnLoad]
    public static class GraphicsShotsMenu
    {
        const string Flag = "Redline.GfxShots";
        /// <summary>File name prefix of the next capture.</summary>
        public const string Prefix = "Redline.GfxPrefix";

        static GraphicsShotsMenu() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        [MenuItem("REDLINE/Graphics/Capture Viewpoints")]
        public static void Capture()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[GraphicsShots] Stop Play Mode first."); return; }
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
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceAssets/Exports/gfx"));
            GraphicsShots.Run(SessionState.GetString(Prefix, "shot"), folder, false);
        }
    }
}

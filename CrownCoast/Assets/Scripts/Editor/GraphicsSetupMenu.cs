using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Redline.EditorTools
{
    /// <summary>Photo mode's focus blur volume, and the menu's links to the atmosphere.</summary>
    public static partial class GraphicsSetup
    {
        [MenuItem("REDLINE/Graphics/Apply 7 - Menu and photo mode")]
        public static void ApplyMenu()
        {
            string path = "Assets/Settings/PhotoFocus.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, path);
            }
            if (!profile.TryGet(out DepthOfField blur))
            {
                blur = profile.Add<DepthOfField>();
                blur.name = nameof(DepthOfField);
                AssetDatabase.AddObjectToAsset(blur, profile);
            }
            blur.mode.Override(DepthOfFieldMode.Bokeh);
            blur.focusDistance.Override(6f);
            blur.focalLength.Override(70f);
            blur.aperture.Override(2.8f);
            EditorUtility.SetDirty(blur);
            EditorUtility.SetDirty(profile);

            Redline.World.Atmosphere atmosphere = null;
            foreach (var found in InScene<Redline.World.Atmosphere>()) atmosphere = found;
            if (atmosphere == null) { Debug.LogError("GraphicsSetup: run Apply 1 first."); return; }
            var volume = Get<Volume>(Child(atmosphere.transform, "FocusVolume"));
            volume.isGlobal = true;
            volume.priority = 20f;
            volume.sharedProfile = profile;
            volume.enabled = false;

            foreach (var menu in InScene<Redline.UI.GameMenu>())
            {
                var serialized = new SerializedObject(menu);
                serialized.FindProperty("atmosphere").objectReferenceValue = atmosphere;
                serialized.FindProperty("focusVolume").objectReferenceValue = volume;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorSceneManager.MarkSceneDirty(menu.gameObject.scene);
            }
            SaveAll();
            Debug.Log("GraphicsSetup: menu and photo mode applied.");
        }
    }
}

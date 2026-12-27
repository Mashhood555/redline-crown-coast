#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Redline.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Redline.Dev
{
    /// <summary>
    /// Development builds only. Started with
    ///   -redlineShots spots.txt -redlineOut folder [-redlineVariants default,nopost,...]
    /// Each spot line is "name px py pz tx ty tz". Saves one screenshot per variant and spot, then quits.
    /// Variants: default, nopost (no post-processing), srpon (SRP Batcher back on).
    /// </summary>
    public class BuildShots : MonoBehaviour
    {
        string spotsPath, outDir;
        string[] variants;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            string[] args = Environment.GetCommandLineArgs();
            string Arg(string name)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            }
            if (Arg("-redlineShots") == null) return;
            var shots = new GameObject("BuildShots").AddComponent<BuildShots>();
            shots.spotsPath = Arg("-redlineShots");
            shots.outDir = Arg("-redlineOut") ?? ".";
            shots.variants = (Arg("-redlineVariants") ?? "default").Split(',');
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Directory.CreateDirectory(outDir);
            Camera cam = Camera.main;
            if (cam.TryGetComponent(out VehicleCamera follow)) follow.enabled = false;
            var data = cam.GetUniversalAdditionalCameraData();
            yield return new WaitForSecondsRealtime(2f);

            foreach (string variant in variants)
            {
                Action restore = Apply(variant, data);
                foreach (string line in File.ReadAllLines(spotsPath))
                {
                    string[] f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (f.Length < 7) continue;
                    float N(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
                    var position = new Vector3(N(1), N(2), N(3));
                    cam.transform.SetPositionAndRotation(position, Quaternion.LookRotation(new Vector3(N(4), N(5), N(6)) - position));
                    cam.fieldOfView = 60f;
                    for (int i = 0; i < 30; i++) yield return null;
                    float started = Time.realtimeSinceStartup;
                    for (int i = 0; i < 240; i++) yield return null;
                    float fps = 240f / (Time.realtimeSinceStartup - started);
                    yield return new WaitForEndOfFrame();
                    Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(outDir, $"{variant}_{f[0]}.png"), shot.EncodeToPNG());
                    Color32[] pixels = shot.GetPixels32();
                    Count(pixels, shot.width, c => c.r >= 250 && c.g >= 250 && c.b >= 250, out int white, out int whiteArea);
                    Count(pixels, shot.width, c => c.r <= 2 && c.g <= 2 && c.b <= 2, out int black, out int blackArea);
                    File.AppendAllText(Path.Combine(outDir, "blobs.txt"),
                        $"{variant} {f[0]}: white blobs {white} ({whiteArea} px), black blobs {black} ({blackArea} px), {fps:F0} fps, focused {Application.isFocused}\n");
                    Destroy(shot);
                }
                restore();
            }
            Application.Quit();
        }

        /// <summary>Connected areas of at least 30 pixels that pass the test.</summary>
        static void Count(Color32[] pixels, int width, Predicate<Color32> test, out int blobs, out int area)
        {
            const int smallest = 30;
            var seen = new bool[pixels.Length];
            var open = new Stack<int>();
            blobs = 0;
            area = 0;
            void Visit(int i)
            {
                if (seen[i] || !test(pixels[i])) return;
                seen[i] = true;
                open.Push(i);
            }
            for (int start = 0; start < pixels.Length; start++)
            {
                Visit(start);
                int size = 0;
                while (open.Count > 0)
                {
                    int i = open.Pop();
                    size++;
                    if (i % width > 0) Visit(i - 1);
                    if (i % width < width - 1) Visit(i + 1);
                    if (i >= width) Visit(i - width);
                    if (i + width < pixels.Length) Visit(i + width);
                }
                if (size < smallest) continue;
                blobs++;
                area += size;
            }
        }

        static Action Apply(string variant, UniversalAdditionalCameraData data)
        {
            switch (variant)
            {
                case "nopost":   // shows bad pixels as they are, before Stop NaNs and bloom
                {
                    bool was = data.renderPostProcessing;
                    data.renderPostProcessing = false;
                    return () => data.renderPostProcessing = was;
                }
                case "srpon":    // the broken configuration, kept to compare against
                    GraphicsSettings.useScriptableRenderPipelineBatching = true;
                    return () => GraphicsSettings.useScriptableRenderPipelineBatching = false;
                default: return () => { };
            }
        }
    }
}
#endif

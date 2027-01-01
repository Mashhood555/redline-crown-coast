#if DEBUG || UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Redline.Events;
using Redline.Police;
using Redline.Racing;
using Redline.UI;
using Redline.Vehicle;
using Redline.World;
using UnityEngine;

namespace Redline.Dev
{
    /// <summary>
    /// Ten fixed viewpoints for judging the graphics: saves {prefix}_{name}.png and the frame rate of each.
    /// Editor: REDLINE/Graphics menu. Development build: -redlineGfx prefix -redlineOut folder.
    /// </summary>
    public class GraphicsShots : MonoBehaviour
    {
        VehicleController car;
        VehicleInput input;
        VehicleCamera follow;
        Camera cam;
        EventManager events;
        RaceManager races;
        PoliceManager police;
        GameMenu menu;
        Hud hud;
        string prefix, folder;
        StreamWriter report;
        Action<string> prepare;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-redlineGfx"), o = Array.IndexOf(args, "-redlineOut");
            if (i < 0 || o < 0 || o + 1 >= args.Length) return;
            Run(args[i + 1], args[o + 1], true);
        }

        /// <summary>Creates the runner in the loaded scene. quit: close the player when done.</summary>
        public static GraphicsShots Run(string prefix, string folder, bool quit, Action<string> prepare = null)
        {
            var shots = new GameObject("GraphicsShots").AddComponent<GraphicsShots>();
            shots.prefix = prefix;
            shots.folder = folder;
            shots.prepare = prepare;
            shots.StartCoroutine(shots.RunAll(quit));
            return shots;
        }

        T Find<T>() where T : Component
        {
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>();
                if (found != null) return found;
            }
            return null;
        }

        IEnumerator RunAll(bool quit)
        {
            Application.runInBackground = true;
            yield return null;
            car = Find<VehicleController>();
            events = Find<EventManager>();
            races = Find<RaceManager>();
            police = Find<PoliceManager>();
            menu = Find<GameMenu>();
            hud = Find<Hud>();
            follow = Find<VehicleCamera>();
            cam = follow.GetComponent<Camera>();
            input = car.GetComponent<VehicleInput>();

            string save = Path.Combine(Application.temporaryCachePath, "redline_gfx.json");
            File.Delete(save);
            events.UseRecords(save);
            events.Records.Settings.fullScreen = false;       // the pictures are 1920 x 1080
            events.Records.Settings.quality = prefix.Contains("medium") ? 0 : 1;
            events.Records.Settings.timeOfDay = prefix.Contains("sunset") ? 1 : prefix.Contains("night") ? 2 : 0;
            menu.Drive();
            yield return null;
            if (police != null) police.enabled = false;       // random patrols would change the pictures

#if UNITY_EDITOR
            UnityEditor.PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Graphics 1080p");
#else
            Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
#endif
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Directory.CreateDirectory(folder);
            report = new StreamWriter(Path.Combine(folder, prefix + "_fps.txt")) { AutoFlush = true };
            report.WriteLine("viewpoint | average FPS | worst frame ms | resolution | focused");
            input.SetOverride(0f, 0f, 0f, true);
            // The prefix picks the look: "..._sunset", "..._night", "..._medium".
            var atmosphere = Find<Atmosphere>();
            if (atmosphere != null)
            {
                atmosphere.Apply(prefix.Contains("sunset") ? TimeOfDay.Sunset
                    : prefix.Contains("night") ? TimeOfDay.Night : TimeOfDay.Day);
                atmosphere.SetLevel(prefix.Contains("medium") ? GraphicsLevel.Medium : GraphicsLevel.High);
            }
            yield return new WaitForSecondsRealtime(3f);
            prepare?.Invoke("start");

            RoadMap map = events.Map;
            Vector3 home = car.transform.position;
            Quaternion homeRotation = car.transform.rotation;
            follow.enabled = false;
            hud.Visible = false;

            // Scenic views: eye and target are relative to the road, so they need no hand-placed objects.
            Vector3 Road(float s, float side, float up)
            {
                Vector3 d = map.Direction(s);
                return map.At(s) + new Vector3(d.z, 0f, -d.x) * side + Vector3.up * up;
            }
            RoadMap.Road Named(string n) => Array.Find(map.roads, r => r.name == n);
            Vector3 avenue = Named("Avenue 1200").points[10];

            yield return View("01_waterfront", Road(6380f, -5f, 4.5f), Road(6470f, 8f, 1f), 62f);
            yield return View("02_city_street", avenue + new Vector3(-3f, 3f, 0f), avenue + new Vector3(1f, 6f, 90f), 62f);
            yield return View("03_highway", Road(30f, 3f, 3.5f), Road(120f, -1f, 1f), 62f);
            yield return View("04_mountain_pass", Road(3920f, -2f, 5f), Road(4010f, 2f, 0f), 62f);
            yield return View("05_summit", Road(2900f, 6f, 9f), Road(3020f, -10f, 0f), 65f);
            Terrain terrain = Find<Terrain>();
            Vector3 wood = new Vector3(1150f, 0f, 1350f);
            wood.y = terrain.SampleHeight(wood) + terrain.transform.position.y + 4f;
            yield return View("06_forest", wood, wood + new Vector3(40f, -3f, 40f), 60f);

            // Close-ups: the car parked on the waterfront.
            car.Teleport(map.At(6450f) + Vector3.up * 0.05f, Quaternion.LookRotation(map.Direction(6450f)));
            yield return new WaitForSecondsRealtime(1.5f);
            Transform c = car.transform;
            yield return View("07_car_front", c.TransformPoint(2.7f, 1.15f, 4.3f), c.TransformPoint(0f, 0.55f, 0.2f), 40f);
            yield return View("08_car_rear", c.TransformPoint(-2.4f, 1.3f, -4.4f), c.TransformPoint(0f, 0.6f, -0.3f), 40f);
            Transform seat = c.Find("Model/CockpitCam");
            float near = cam.nearClipPlane;
            cam.nearClipPlane = 0.05f;
            yield return View("09_cockpit", seat.position, seat.position + Quaternion.AngleAxis(6f, c.right) * c.forward, 65f);
            cam.nearClipPlane = near;

            // Six cars on the grid of the city race, seen by the normal chase camera.
            car.Teleport(home, homeRotation);
            follow.enabled = true;
            menu.StartRace(1, RaceMode.Race, Difficulty.Normal);
            yield return new WaitForSecondsRealtime(1f);
            hud.Visible = false;
            follow.Snap();
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Capture("10_six_car_race");
            races.Quit();

            prepare?.Invoke("end");
            report.WriteLine("DONE");
            report.Dispose();
            input.ClearOverride();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            if (quit) Application.Quit();
#endif
        }

        IEnumerator View(string name, Vector3 eye, Vector3 target, float fov)
        {
            cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye));
            cam.fieldOfView = fov;
            yield return new WaitForSecondsRealtime(2f);      // let temporal effects and streaming settle
            yield return Capture(name);
        }

        IEnumerator Capture(string name)
        {
            int frames = 0;
            float seconds = 0f, worst = 0f;
            bool focused = true;
            yield return null;
            while (seconds < 3f)
            {
                yield return null;
                frames++;
                seconds += Time.unscaledDeltaTime;
                worst = Mathf.Max(worst, Time.unscaledDeltaTime);
                focused &= Application.isFocused;
            }
#if UNITY_EDITOR
            focused = UnityEditorInternal.InternalEditorUtility.isApplicationActive;
#endif
            yield return new WaitForEndOfFrame();
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(folder, $"{prefix}_{name}.png"), shot.EncodeToPNG());
            report.WriteLine(string.Format(Inv, "{0} | {1:F1} | {2:F1} | {3}x{4} | {5}",
                name, frames / seconds, worst * 1000f, shot.width, shot.height, focused));
            Destroy(shot);
        }
    }
}
#endif

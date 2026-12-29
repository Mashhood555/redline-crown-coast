#if DEBUG || UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Redline.Events;
using Redline.UI;
using Redline.Vehicle;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace Redline.Dev
{
    /// <summary>
    /// Development builds only: plays through the menus, a speed trap and a fast run, and reports what it saw.
    ///   -redlineCheck folder -redlinePhase 1|2|activities -redlineSave file
    /// Phase 2 is a second launch with the same save file, to see that records and settings came back.
    /// </summary>
    public partial class BuildCheck : MonoBehaviour
    {
        string outDir, phase;
        GameMenu menu;
        Hud hud;
        EventManager events;
        VehicleController car;
        Camera cam;
        Gamepad pad;
        int errors;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            string[] args = Environment.GetCommandLineArgs();
            string Arg(string name)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            }
            // Never against the player's own records.
            if (Arg("-redlineCheck") == null || Arg("-redlineSave") == null) return;
            var check = new GameObject("BuildCheck").AddComponent<BuildCheck>();
            check.outDir = Arg("-redlineCheck");
            check.phase = Arg("-redlinePhase") ?? "1";
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;
            Directory.CreateDirectory(outDir);
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (menu == null) menu = root.GetComponentInChildren<GameMenu>();
                if (hud == null) hud = root.GetComponentInChildren<Hud>();
                if (events == null) events = root.GetComponentInChildren<EventManager>();
            }
            car = events.Car;
            cam = Camera.main;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            pad = InputSystem.AddDevice<Gamepad>();
            yield return Wait(4f);

            yield return phase == "1" ? First() : phase == "activities" ? Activities() : Second();

            Line($"phase {phase}: console errors {errors}, {Screen.width}x{Screen.height}, {Screen.fullScreenMode}");
            Line($"phase {phase}: DONE");
            Application.Quit();
        }

        void CountErrors(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            errors++;
            File.AppendAllText(Path.Combine(outDir, "check.txt"), "  CONSOLE " + message + "\n" + stack + "\n");
        }

        void Line(string text) => File.AppendAllText(Path.Combine(outDir, "check.txt"), text + "\n");
        void Check(string what, bool pass, string measured) => Line($"{(pass ? "PASS" : "FAIL")} | {what} | {measured}");
        static string F(float v, int decimals = 2) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);

        static IEnumerator Wait(float seconds)
        {
            for (float until = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < until;) yield return null;
        }

        IEnumerator Press(GamepadButton button)
        {
            InputSystem.QueueStateEvent(pad, new GamepadState(button));
            yield return Wait(0.2f);
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return Wait(0.3f);
        }

        static string Selected() => EventSystem.current.currentSelectedGameObject != null
            ? EventSystem.current.currentSelectedGameObject.name : "nothing";

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(outDir, name), shot.EncodeToPNG());
            Destroy(shot);
        }

        IEnumerator First()
        {
            Vector3 parked = car.Body.position, eye = cam.transform.position;
            yield return Wait(3f);
            Check("starts on the main menu, camera circling a parked car",
                menu.Page == MenuPage.Main && Vector3.Distance(parked, car.Body.position) < 0.3f && Vector3.Distance(eye, cam.transform.position) > 0.3f,
                $"page {menu.Page}, car moved {F(Vector3.Distance(parked, car.Body.position))} m, camera {F(Vector3.Distance(eye, cam.transform.position))} m");
            yield return Shot("build_menu.png");

            yield return Press(GamepadButton.DpadDown);
            string second = Selected();
            yield return Press(GamepadButton.South);
            MenuPage opened = menu.Page;
            yield return Press(GamepadButton.East);
            MenuPage returned = menu.Page;
            yield return Press(GamepadButton.South);   // Drive is selected again
            Check("menu by gamepad", second == "Events" && opened == MenuPage.Events && returned == MenuPage.Main && menu.Page == MenuPage.None && !Cursor.visible,
                $"down: {second}, A: {opened}, B: {returned}, A: {menu.Page}, cursor {Cursor.visible}");

            // Pause, then change two settings: volume down one step and motion blur off.
            yield return Press(GamepadButton.Start);
            float time = Time.time;
            yield return Wait(1f);
            Check("pause stops time and sound", menu.Page == MenuPage.Pause && Time.time == time && AudioListener.pause,
                $"page {menu.Page}, {F(Time.time - time)} s passed, audio paused {AudioListener.pause}");
            yield return Shot("build_pause.png");
            for (int i = 0; i < 6; i++) yield return Press(GamepadButton.DpadDown);   // past Races, Drift, Police Chase
            yield return Press(GamepadButton.South);
            yield return Press(GamepadButton.DpadLeft);
            yield return Press(GamepadButton.DpadDown);
            yield return Press(GamepadButton.South);
            GameSettings s = events.Records.Settings;
            Check("settings changed", !s.motionBlur && Mathf.Approximately(s.masterVolume, 0.9f), $"volume {F(s.masterVolume)}, motion blur {s.motionBlur}");
            yield return Shot("build_settings.png");
            yield return Press(GamepadButton.East);
            yield return Press(GamepadButton.East);

            // Events page, "Go there" on the first speed trap.
            SpeedTrap trap = events.Traps[0];
            menu.Open(MenuPage.Pause);
            menu.Open(MenuPage.Events);
            yield return Wait(0.3f);
            yield return Press(GamepadButton.South);
            Check("Go there", menu.Page == MenuPage.None && events.Map.OffRoad(car.Body.position) <= 0f,
                $"page {menu.Page}, {F(Vector3.Distance(car.Body.position, trap.transform.position), 0)} m before {trap.data.title}");

            yield return FastRun(trap);
        }

        IEnumerator FastRun(SpeedTrap trap)
        {
            EventResult? result = null;
            events.Finished += r => result = r;
            RoadMap map = events.Map;
            VehicleInput input = events.Input;
            float s = trap.data.s - 150f, started = Time.time, seen = -1f;
            float lowest = float.MaxValue, lowestGround = float.MaxValue, highestRoof = float.MinValue, top = 0f, worstShown = 0f;
            bool shot = false, hudShot = false;
            var hits = new RaycastHit[16];
            var frame = new WaitForEndOfFrame();
            while (Time.time - started < 25f && s < trap.data.s + 1100f)
            {
                s = map.Nearest(car.Body.position, s, 20f);
                Vector3 local = car.transform.InverseTransformPoint(map.At(s + Mathf.Clamp(car.Speed * 0.6f, 12f, 40f)));
                input.SetOverride(1f, 0f, Mathf.Clamp(Mathf.Atan2(local.x, local.z) * 6f, -1f, 1f), false);
                yield return frame;

                lowest = Mathf.Min(lowest, cam.transform.position.y - car.transform.position.y);
                int count = Physics.RaycastNonAlloc(cam.transform.position + Vector3.up, Vector3.down, hits, 30f, ~0, QueryTriggerInteraction.Ignore);
                float nearest = float.MaxValue;
                for (int i = 0; i < count; i++)
                    if (hits[i].collider.attachedRigidbody != car.Body) nearest = Mathf.Min(nearest, hits[i].distance);
                if (nearest < float.MaxValue) lowestGround = Mathf.Min(lowestGround, nearest - 1f);
                for (int end = -1; end <= 1; end += 2)
                    highestRoof = Mathf.Max(highestRoof, cam.WorldToViewportPoint(car.transform.TransformPoint(0f, 1.15f, end * 0.6f)).y);
                top = Mathf.Max(top, car.SpeedKmh);
                // The HUD reads in LateUpdate, just before this.
                worstShown = Mathf.Max(worstShown, Mathf.Abs(hud.Speedometer.ShownSpeed - car.SpeedKmh));

                if (result.HasValue && seen < 0f) seen = Time.time;
                if (!hudShot && seen >= 0f && Time.time - seen > 0.5f) { hudShot = true; yield return Shot("build_hud.png"); }
                if (!shot && car.SpeedKmh > 230f) { shot = true; yield return Shot("build_fast.png"); }
            }
            input.SetOverride(0f, 1f, 0f, false);

            SaveData.Record record = events.Records.Get(trap.data.id);
            Check("speed trap", result.HasValue && record != null && Mathf.Approximately(record.best, result.Value.number),
                result.HasValue ? $"{result.Value.title} {result.Value.value}, {result.Value.stars} stars, saved {F(record?.best ?? -1f)}" : "no reading");
            Check("HUD speed", worstShown <= 1.5f, $"worst {F(worstShown)} km/h off");
            Check("camera at speed", lowest >= 1.9f && lowestGround >= 1.2f && highestRoof < 0.5f,
                $"top {F(top, 0)} km/h, lowest {F(lowest)} m above car, {F(lowestGround)} m above ground, roof at most {F(highestRoof, 3)}");
            if (record != null) File.WriteAllText(Path.Combine(outDir, "expected.txt"), F(record.best, 4));
        }

        IEnumerator Second()
        {
            SpeedTrap trap = events.Traps[0];
            SaveData.Record record = events.Records.Get(trap.data.id);
            string expected = File.ReadAllText(Path.Combine(outDir, "expected.txt"));
            GameSettings s = events.Records.Settings;
            Check("record kept after restart", record != null && F(record.best, 4) == expected,
                $"best {(record != null ? F(record.best, 4) : "none")}, was {expected}");
            Check("settings kept after restart", !s.motionBlur && Mathf.Approximately(s.masterVolume, 0.9f) && Mathf.Approximately(AudioListener.volume, 0.9f),
                $"volume {F(s.masterVolume)}, applied {F(AudioListener.volume)}, motion blur {s.motionBlur}");
            menu.Open(MenuPage.Events);
            yield return Wait(0.5f);
            yield return Shot("build_events.png");
        }
    }
}
#endif

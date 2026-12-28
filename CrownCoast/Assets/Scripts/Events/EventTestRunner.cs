#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Redline.UI;
using Redline.Vehicle;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace Redline.Events
{
    /// <summary>
    /// Editor-only. REDLINE/Run Event Tests checks the events and HUD; REDLINE/Measure Event Targets drives them to
    /// set the drift star scores and sprint medal times. Both write to ../SourceAssets/Exports and leave Play Mode.
    /// </summary>
    public class EventTestRunner : MonoBehaviour
    {
        const float FastTimeScale = 4f;    // fixedDeltaTime is unchanged, so the physics is identical
        const float WheelBase = 2.7f;
        const float TargetFps = 85f;

        EventManager events;
        VehicleController car;
        VehicleInput input;
        Hud hud;
        GameMenu menu;
        Vector3 home;
        Quaternion homeRotation;
        RoadMap map;
        StreamWriter file;
        string exports;
        bool measure;
        readonly List<string> rows = new List<string>();
        readonly List<EventResult> results = new List<EventResult>();
        readonly WaitForFixedUpdate step = new WaitForFixedUpdate();
        float[] limit;
        const float Ds = 4f;
        int errors;

        public void Begin(EventManager manager, Hud display, bool measureTargets)
        {
            events = manager;
            hud = display;
            menu = events.transform.parent.GetComponentInChildren<GameMenu>();
            home = manager.Car.transform.position;
            homeRotation = manager.Car.transform.rotation;
            measure = measureTargets;
            car = manager.Car;
            input = manager.Input;
            map = manager.Map;
            exports = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceAssets/Exports"));
            Directory.CreateDirectory(exports);
            file = new StreamWriter(Path.Combine(exports, measure ? "event_targets.txt" : "event_tests.txt")) { AutoFlush = true };
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;
            events.UseRecords(TempSave("run"));
            events.Finished += results.Add;
            StartCoroutine(measure ? Measure() : RunAll());
        }

        static string TempSave(string name)
        {
            string path = Path.Combine(Application.temporaryCachePath, $"redline_test_{name}.json");
            File.Delete(path);
            return path;
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= CountErrors;
            Time.timeScale = 1f;
            if (input != null) input.ClearOverride();
            file?.Dispose();
        }

        void CountErrors(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            errors++;
            file?.WriteLine("  CONSOLE " + type + ": " + message);
        }

        void Log(string line) => file.WriteLine(line);
        static string F(float v, int decimals = 1) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);

        void Result(string test, string target, string measured, bool pass)
        {
            rows.Add($"{test} | {target} | {measured} | {(pass ? "PASS" : "FAIL")}");
            Log($"  {test}: {measured} {(pass ? "PASS" : "FAIL")}");
        }

        IEnumerator RunAll()
        {
            Time.timeScale = FastTimeScale;
            yield return step;
            BuildSpeedLimits();
            yield return Guard("HUD", HudMatches());
            yield return Guard("Menus", Menus());
            yield return Guard("World labels", Labels());
            yield return Guard("Speed traps", Traps());
            yield return Guard("Drift rules", Drifts());
            foreach (Sprint sprint in events.Sprints) yield return Guard(sprint.data.title, SprintRun(sprint));
            yield return Guard("Sprint controls", SprintControls());
            yield return Guard("Save file", SaveFile());
            yield return Guard("Road clear", RoadClear());
            yield return Guard("Frame rate", FrameRate());
            Finish();
        }

        void Finish()
        {
            Log("== SUMMARY (test | target | measured | result) ==");
            foreach (string row in rows) Log(row);
            Log("Console errors during run: " + errors);
            Log("RUN COMPLETE");
            EditorApplication.isPlaying = false;
        }

        /// <summary>A failed or stuck test is reported and the next one still runs.</summary>
        IEnumerator Guard(string name, IEnumerator test)
        {
            Log("== " + name.ToUpperInvariant() + " ==");
            var stack = new Stack<IEnumerator>();
            stack.Push(test);
            float start = Time.realtimeSinceStartup;
            while (stack.Count > 0)
            {
                bool moved;
                try { moved = stack.Peek().MoveNext(); }
                catch (Exception e) { rows.Add(name + " | - | NOT TESTED (" + e.Message + ") | -"); Log("  NOT TESTED: " + e); break; }
                if (!moved) { stack.Pop(); continue; }
                if (stack.Peek().Current is IEnumerator nested) { stack.Push(nested); continue; }
                if (Time.realtimeSinceStartup - start > 400f)
                {
                    rows.Add(name + " | - | NOT TESTED (time limit) | -");
                    Log("  NOT TESTED: time limit");
                    break;
                }
                yield return stack.Peek().Current;
            }
            if (events.State != SprintState.Idle) events.Quit();
            input.ClearOverride();
            Time.timeScale = FastTimeScale;
        }

        // ---------------------------------------------------------------- driving

        /// <summary>Speed for each 4 m of the loop: cornering at 7 m/s2, braking at 7 m/s2 before slow parts.</summary>
        void BuildSpeedLimits()
        {
            const float lateral = 7f, decel = 7f, top = 62f;
            int n = Mathf.CeilToInt(map.Length / Ds);
            limit = new float[n];
            for (int i = 0; i < n; i++)
            {
                float turn = Turn(i * Ds - 6f, i * Ds + 6f) * Mathf.Deg2Rad;
                limit[i] = Mathf.Abs(turn) < 0.002f ? top : Mathf.Min(top, Mathf.Sqrt(lateral * 12f / Mathf.Abs(turn)));
            }
            for (int pass = 0; pass < 2; pass++)
                for (int i = n - 1; i >= 0; i--)
                    limit[i] = Mathf.Min(limit[i], Mathf.Sqrt(Mathf.Pow(limit[(i + 1) % n], 2f) + 2f * decel * Ds));
        }

        /// <summary>Signed heading change between two points of the loop, degrees; positive turns right.</summary>
        float Turn(float a, float b)
        {
            Vector3 u = map.Direction(a), v = map.Direction(b);
            return Vector3.SignedAngle(u, v, Vector3.up);
        }

        float Limit(float s) => limit[Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(s + car.Speed * 0.25f, map.Length) / Ds), 0, limit.Length - 1)];

        float SteerToward(float s, float travel)
        {
            float lookahead = Mathf.Clamp(5f + 0.35f * car.Speed, 8f, 32f);
            Vector3 local = car.transform.InverseTransformPoint(map.At(s + travel * lookahead));
            float alpha = Mathf.Atan2(local.x, local.z);
            float wheelAngle = Mathf.Atan(2f * WheelBase * Mathf.Sin(alpha) / lookahead) * Mathf.Rad2Deg;
            VehicleConfig c = car.Config;
            float t = Mathf.Clamp01(car.Speed / (c.steerFullSpeedKmh / 3.6f));
            return Mathf.Clamp(wheelAngle / Mathf.Lerp(c.maxSteerAngle, c.minSteerAngle, Mathf.SmoothStep(0f, 1f, t)), -1f, 1f);
        }

        void Follow(float s, float travel, float speed)
        {
            float over = car.ForwardSpeed - speed;
            float brake = over > 1f && car.ForwardSpeed > 4f ? Mathf.Clamp01((over - 1f) * 0.25f) : 0f;
            float throttle = brake > 0f ? 0f : Mathf.Clamp01(-over * 0.35f + 0.12f);
            input.SetOverride(throttle, brake, SteerToward(s, travel), false);
        }

        /// <summary>Places the car at rest on the loop. travel is +1 with increasing s, -1 against.</summary>
        IEnumerator Place(float s, float travel)
        {
            input.SetOverride(0f, 0f, 0f, false);
            car.Teleport(map.At(s) + Vector3.up * 0.05f, Quaternion.LookRotation(map.Direction(s) * travel));
            for (int i = 0; i < 40; i++) yield return step;
        }

        /// <summary>Drives along the loop for a distance. speed 0 means as fast as the corners allow.</summary>
        IEnumerator Drive(float from, float travel, float distance, float speed, Action<float> each = null)
        {
            float s = from, gone = 0f, stuck = 0f;
            while (gone < distance)
            {
                Follow(s, travel, speed > 0f ? Mathf.Min(speed, Limit(s)) : Limit(s));
                yield return step;
                float now = map.Nearest(car.Body.position, s, 12f);
                float moved = (Mathf.Repeat(now - s + map.Length * 0.5f, map.Length) - map.Length * 0.5f) * travel;
                gone += moved;
                s = now;
                each?.Invoke(s);
                stuck = moved > 0.02f ? 0f : stuck + Time.fixedDeltaTime;
                if (stuck > 6f) throw new Exception($"car stuck at {car.Body.position.ToString("F0")}");
            }
        }

        /// <summary>
        /// A simple drifter: before a corner it flicks in with the handbrake, then holds the drift on the throttle
        /// while steering along the road. Returns when it is past the end of the zone.
        /// </summary>
        IEnumerator DriftThrough(DriftZone zone, float cruise, float cornerDegrees, float flick, Action eachStep = null)
        {
            float s = zone.data.sStart - 60f, flickLeft = 0f, cooldown = 0f, side = 0f, stuck = 0f;
            yield return Place(s, 1f);
            while (map.Nearest(car.Body.position, s, 12f) < zone.data.sEnd + 12f)
            {
                s = map.Nearest(car.Body.position, s, 12f);
                float ahead = Turn(s + 4f, s + 30f);
                cooldown -= Time.fixedDeltaTime;
                float offset = map.OffRoad(car.Body.position) + map.Loop.width * 0.5f;   // from the centreline
                bool safe = offset < map.Loop.width * 0.5f - 1f;
                if (flickLeft <= 0f && cooldown <= 0f && safe && !car.IsHoldingDrift
                    && Mathf.Abs(ahead) > cornerDegrees && car.SpeedKmh > 45f)
                {
                    flickLeft = flick;
                    side = Mathf.Sign(ahead);
                    cooldown = 2.5f;
                }
                if (flickLeft > 0f)
                {
                    flickLeft -= Time.fixedDeltaTime;
                    input.SetOverride(1f, 0f, side, true);
                }
                else if (car.IsHoldingDrift && safe)
                    input.SetOverride(car.ForwardSpeed < cruise ? 0.85f : 0.35f, 0f, SteerToward(s, 1f), false);
                else Follow(s, 1f, Mathf.Min(cruise, Limit(s) * 1.1f));
                yield return step;
                eachStep?.Invoke();
                stuck = car.Speed > 2f ? 0f : stuck + Time.fixedDeltaTime;
                if (stuck > 4f) { Log($"  drifter stuck at {car.Body.position.ToString("F0")}"); yield break; }
            }
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            Texture2D texture = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(exports, name), texture.EncodeToPNG());
            Destroy(texture);
        }

        // ---------------------------------------------------------------- HUD

        IEnumerator HudMatches()
        {
            yield return Place(400f, 1f);
            float worstSpeed = 0f, worstRevs = 0f;
            int samples = 0, gearWrong = 0, frames = 0;
            float s = 400f;
            Time.timeScale = 1f;
            for (float end = Time.time + 7f; Time.time < end;)
            {
                s = map.Nearest(car.Body.position, s, 12f);
                Follow(s, 1f, 45f);
                yield return new WaitForEndOfFrame();   // after the HUD's LateUpdate
                if (++frames < 5) continue;
                samples++;
                worstSpeed = Mathf.Max(worstSpeed, Mathf.Abs(hud.Speedometer.ShownSpeed - car.SpeedKmh));
                worstRevs = Mathf.Max(worstRevs, Mathf.Abs(hud.Speedometer.ShownRevs - Mathf.Clamp01(car.Rpm / car.Config.limiterRpm)));
                if (hud.Speedometer.ShownGear != car.Gear) gearWrong++;
            }
            yield return Shot("play_hud.png");
            Result("HUD speed matches car", "within 1 km/h", $"worst {F(worstSpeed, 2)} km/h over {samples} frames", samples > 30 && worstSpeed <= 1f);
            Result("HUD gear and revs match car", "same gear, revs within 3 %", $"{gearWrong} gear mismatches, revs worst {F(worstRevs * 100f)} %",
                gearWrong == 0 && worstRevs <= 0.03f);
        }

        // ---------------------------------------------------------------- menus

        Gamepad pad;
        Keyboard keys;
        Mouse mouse;

        /// <summary>Real time, because the pause menu stops game time.</summary>
        static IEnumerator Real(float seconds)
        {
            for (float until = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < until;) yield return null;
        }

        IEnumerator Press(GamepadButton button)
        {
            InputSystem.QueueStateEvent(pad, new GamepadState(button));
            yield return Real(0.15f);
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return Real(0.15f);
        }

        IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keys, new KeyboardState(key));
            yield return Real(0.15f);
            InputSystem.QueueStateEvent(keys, new KeyboardState());
            yield return Real(0.15f);
        }

        IEnumerator Click(Component target)
        {
            // An overlay canvas has screen pixels as world units.
            var corners = new Vector3[4];
            ((RectTransform)target.transform).GetWorldCorners(corners);
            Vector2 at = (corners[0] + corners[2]) * 0.5f;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
            yield return Real(0.15f);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at }.WithButton(MouseButton.Left));
            yield return Real(0.15f);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
            yield return Real(0.15f);
        }

        static string Selected() => EventSystem.current.currentSelectedGameObject != null
            ? EventSystem.current.currentSelectedGameObject.name : "nothing";

        Selectable Control(string name)
        {
            foreach (Selectable s in menu.Controls)
                if (s.name == name) return s;
            throw new Exception($"no control '{name}' on the {menu.Page} page");
        }

        IEnumerator Menus()
        {
            Time.timeScale = 1f;
            car.Teleport(home, homeRotation);
            input.SetOverride(0f, 0f, 0f, false);
            yield return Real(1f);
            pad = InputSystem.AddDevice<Gamepad>();
            keys = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
            InputSettings.EditorInputBehaviorInPlayMode editor = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            try
            {
                // Main menu: the car ignores input while the camera circles it.
                menu.Open(MenuPage.Main);
                input.SetOverride(1f, 0f, 0.5f, false);
                Vector3 parked = car.Body.position, camera = Camera.main.transform.position;
                yield return Real(3f);
                Result("Main menu: no input reaches the car", "moved < 0.3 m",
                    $"moved {F(Vector3.Distance(parked, car.Body.position), 2)} m at full throttle", Vector3.Distance(parked, car.Body.position) < 0.3f);
                float circled = Vector3.Distance(camera, Camera.main.transform.position);
                Result("Main menu: camera circles the car", "moves, stays 4-8 m away",
                    $"moved {F(circled)} m, {F(Vector3.Distance(Camera.main.transform.position, car.Body.position))} m from the car",
                    circled > 0.5f && Vector3.Distance(Camera.main.transform.position, car.Body.position) < 8f);
                input.ClearOverride();
                yield return Shot("play_menu.png");
                car.Teleport(map.At(400f) + Vector3.up * 0.05f, Quaternion.LookRotation(map.Direction(400f)));

                yield return Press(GamepadButton.DpadDown);
                string second = Selected();
                yield return Press(Key.UpArrow);
                Result("Menu: gamepad and keyboard move the selection", "Events, then Drive", $"{second}, then {Selected()}",
                    second == "Events" && Selected() == "Drive");
                yield return Press(Key.Enter);
                Result("Menu: Enter drives", "menu closed, cursor hidden", $"page {menu.Page}, cursor {Cursor.visible}",
                    menu.Page == MenuPage.None && !Cursor.visible);

                // Pause while moving: everything stops.
                input.SetOverride(1f, 0f, 0f, false);
                yield return Real(2f);
                yield return Press(Key.Escape);
                Vector3 frozen = car.Body.position;
                float time = Time.time, speed = car.SpeedKmh;
                yield return Real(2f);
                Result("Pause: Esc stops the game", "no movement or game time, sound paused",
                    $"page {menu.Page}, moved {F(Vector3.Distance(frozen, car.Body.position), 2)} m, time {F(Time.time - time, 2)} s, audio paused {AudioListener.pause}",
                    menu.Page == MenuPage.Pause && car.Body.position == frozen && Time.time == time && AudioListener.pause && speed > 10f);
                yield return Shot("play_pause.png");
                yield return Press(Key.Escape);
                Result("Pause: Esc resumes", "running again", $"page {menu.Page}, time scale {F(Time.timeScale)}, audio paused {AudioListener.pause}",
                    menu.Page == MenuPage.None && Time.timeScale == 1f && !AudioListener.pause);
                input.ClearOverride();

                // Sprint timer.
                events.Begin(events.Sprints[0]);
                while (events.State == SprintState.Countdown) yield return step;
                yield return Real(1f);
                yield return Press(GamepadButton.Start);
                float race = events.RaceTime;
                yield return Real(2f);
                Result("Pause: sprint timer stops", "unchanged over 2 s", $"page {menu.Page}, {F(race, 2)} -> {F(events.RaceTime, 2)} s",
                    menu.Page == MenuPage.Pause && race > 0.3f && events.RaceTime == race);

                // Every page by gamepad, mouse and keyboard.
                yield return Click(Control("Settings"));
                bool byMouse = menu.Page == MenuPage.Settings;
                Result("Menu: mouse click opens a page", "Settings", menu.Page.ToString(), byMouse);
                if (!byMouse) menu.Open(MenuPage.Settings);
                yield return Settings();
                yield return Press(GamepadButton.East);
                Result("Menu: gamepad B goes back", "Pause", menu.Page.ToString(), menu.Page == MenuPage.Pause);

                menu.Open(MenuPage.Controls);
                yield return Shot("play_controls.png");
                menu.Open(MenuPage.Credits);
                yield return Shot("play_credits.png");
                string credits = "";
                foreach (TMPro.TMP_Text t in menu.GetComponentsInChildren<TMPro.TMP_Text>()) credits += t.text;
                Result("Credits: required entries", "SDC PERFORMANCE, Tom Haigh, both modified",
                    $"SDC {credits.Contains("SDC PERFORMANCE")}, Haigh {credits.Contains("Tom Haigh")}, 'Modified' x{credits.Split(new[] { "Modified for" }, StringSplitOptions.None).Length - 1}",
                    credits.Contains("SDC PERFORMANCE") && credits.Contains("Tom Haigh") && credits.Split(new[] { "Modified for" }, StringSplitOptions.None).Length == 3);

                yield return GoThere();

                menu.Open(MenuPage.Pause);
                yield return Click(Control("Go to start"));
                Result("Pause: Go to start", "back on the start spot", $"page {menu.Page}, {F(Vector3.Distance(car.Body.position, home))} m from it",
                    menu.Page == MenuPage.None && Vector3.Distance(car.Body.position, home) < 1f);
                menu.Open(MenuPage.Pause);
                yield return Click(Control("Main menu"));
                Result("Pause: Main menu", "main menu, unpaused", $"page {menu.Page}, time scale {F(Time.timeScale)}",
                    menu.Page == MenuPage.Main && Time.timeScale == 1f);
            }
            finally
            {
                menu.Drive();
                InputSystem.settings.backgroundBehavior = background;
                InputSystem.settings.editorInputBehaviorInPlayMode = editor;
                InputSystem.RemoveDevice(pad);
                InputSystem.RemoveDevice(keys);
                InputSystem.RemoveDevice(mouse);
            }
        }

        IEnumerator Settings()
        {
            events.Records.Submit("kept", 1f, 1, false);
            yield return Shot("play_settings.png");

            // The volume slider is selected first: two steps left with the gamepad.
            yield return Press(GamepadButton.DpadLeft);
            yield return Press(GamepadButton.DpadLeft);
            float volume = AudioListener.volume;
            foreach (string name in new[] { "Motion blur", "Camera shake", "Full screen", "Speed units" }) yield return Toggle(name);
            var saved = new SaveData(events.Records.Path);
            GameSettings s = saved.Settings;
            VehicleCamera follow = Camera.main.GetComponent<VehicleCamera>();
            Result("Settings: applied", "volume 0.8, blur and shake off, mph",
                $"volume {F(volume, 2)}, blur {follow.MotionBlurEnabled}, shake {follow.ShakeEnabled}, mph {Units.Mph}",
                Mathf.Approximately(volume, 0.8f) && !follow.MotionBlurEnabled && !follow.ShakeEnabled && Units.Mph);
            Result("Settings: saved with the progress file", "same after reload",
                $"volume {F(s.masterVolume, 2)}, blur {s.motionBlur}, shake {s.cameraShake}, full screen {s.fullScreen}, mph {s.mph}",
                Mathf.Approximately(s.masterVolume, 0.8f) && !s.motionBlur && !s.cameraShake && !s.fullScreen && s.mph && saved.Get("kept") != null);

            yield return Click(Control("Reset progress"));
            yield return Click(Control("Cancel"));
            bool kept = events.Records.Get("kept") != null;
            yield return Click(Control("Reset progress"));
            yield return Click(Control("Erase"));
            saved = new SaveData(events.Records.Path);
            Result("Settings: reset progress asks first", "Cancel keeps, Erase clears results, settings stay",
                $"after cancel {(kept ? "kept" : "gone")}, after erase {(saved.Get("kept") == null ? "cleared" : "still there")}, mph {saved.Settings.mph}",
                kept && saved.Get("kept") == null && saved.Settings.mph);

            // Back to the defaults for the other tests; the speedometer is read in mph on the way.
            events.Quit();
            menu.Drive();
            input.SetOverride(1f, 0f, 0f, false);
            yield return Real(2.5f);
            yield return new WaitForEndOfFrame();
            Result("Settings: speedometer in mph", "0.621 of km/h while moving",
                $"shows {hud.Speedometer.ShownSpeed}, car {F(car.SpeedKmh)} km/h",
                car.SpeedKmh > 30f && Mathf.Abs(hud.Speedometer.ShownSpeed - car.SpeedKmh * 0.621371f) <= 1f);
            input.SetOverride(0f, 1f, 0f, false);
            events.UseRecords(TempSave("run"));
            yield return Real(0.2f);
            menu.Open(MenuPage.Pause);
            menu.Open(MenuPage.Settings);
        }

        IEnumerator Toggle(string label)
        {
            // Each row is a label and a button showing the value, in the order of the controls after the slider.
            int index = Array.IndexOf(new[] { "Motion blur", "Camera shake", "Full screen", "Speed units" }, label) + 1;
            yield return Click(menu.Controls[index]);
        }

        IEnumerator GoThere()
        {
            var places = new List<(string title, float s, Vector3 at)>();
            foreach (SpeedTrap t in events.Traps) places.Add((t.data.title, t.data.s, t.transform.position));
            foreach (DriftZone z in events.Zones) places.Add((z.data.title, z.data.sStart, z.startGate.transform.position));
            foreach (Sprint s in events.Sprints) places.Add((s.data.title, s.data.sStart, s.startPoint.position));

            menu.Open(MenuPage.Pause);
            menu.Open(MenuPage.Events);
            yield return Shot("play_events.png");
            int buttons = menu.Controls.Count - 1;
            Result("Events page lists every event", "7", buttons.ToString(), buttons == 7);

            var contacts = car.GetComponent<CarContacts>();
            for (int i = 0; i < places.Count; i++)
            {
                menu.Open(MenuPage.Pause);
                menu.Open(MenuPage.Events);
                int hitsBefore = contacts.Hits;
                yield return Click(menu.Controls[i]);
                input.SetOverride(0f, 0f, 0f, false);
                yield return Real(1.2f);
                float run = Mathf.Repeat(places[i].s - map.Nearest(car.Body.position, places[i].s - 150f, 40f), map.Length);
                float toGate = Vector3.Distance(car.Body.position, places[i].at);
                bool ok = menu.Page == MenuPage.None && map.OffRoad(car.Body.position) <= 0f && Vector3.Dot(car.transform.up, Vector3.up) > 0.95f
                          && Mathf.Abs(run - 150f) < 5f && car.SpeedKmh < 3f && contacts.Hits == hitsBefore;
                Result($"Go there: {places[i].title}", "on the road, upright, 150 m before",
                    $"{F(run, 0)} m before ({F(toGate, 0)} m straight), off road {F(map.OffRoad(car.Body.position))} m, up {F(Vector3.Dot(car.transform.up, Vector3.up), 2)}, {F(car.SpeedKmh)} km/h",
                    ok);
            }
            input.ClearOverride();
        }

        // ---------------------------------------------------------------- world labels

        IEnumerator Labels()
        {
            int checkedViews = 0, overlaps = 0, most = 0;
            string worst = "";
            for (float s = 0f; s < map.Length; s += 250f)
            {
                car.Teleport(map.At(s) + Vector3.up * 0.1f, Quaternion.LookRotation(map.Direction(s)));
                Camera.main.GetComponent<VehicleCamera>().Snap();
                yield return null;
                yield return null;
                var shown = new List<Rect>(hud.Markers.ShownLabels());
                checkedViews++;
                most = Mathf.Max(most, shown.Count);
                for (int a = 0; a < shown.Count; a++)
                    for (int b = a + 1; b < shown.Count; b++)
                        if (shown[a].Overlaps(shown[b])) { overlaps++; worst = $"at s {F(s, 0)}"; }
            }
            Result("World labels do not overlap", "0 overlapping pairs",
                $"{overlaps} in {checkedViews} views round the loop, up to {most} labels at once {worst}", overlaps == 0);
        }

        // ---------------------------------------------------------------- traps

        IEnumerator Traps()
        {
            bool shot = false;
            foreach (SpeedTrap trap in events.Traps)
                foreach (float travel in new[] { 1f, -1f })
                {
                    results.Clear();
                    float start = trap.data.s - travel * 140f;
                    yield return Place(start, travel);
                    float atLine = -1f, before = trap.gate.Along(car.Body.position), speedBefore = 0f;
                    yield return Drive(start, travel, 200f, 33f, s =>
                    {
                        float along = trap.gate.Along(car.Body.position);
                        if (atLine < 0f && along * before < 0f)
                            atLine = Mathf.Lerp(speedBefore, car.SpeedKmh, before / (before - along));
                        before = along;
                        speedBefore = car.SpeedKmh;
                    });
                    List<EventResult> mine = results.FindAll(r => r.title == trap.data.title);
                    float measured = mine.Count > 0 ? mine[0].number : -1f;
                    Result($"{trap.data.title}, {(travel > 0f ? "with" : "against")} s", "once, within 1 km/h",
                        $"{mine.Count} reading(s): {F(measured)} vs {F(atLine)} km/h", mine.Count == 1 && Mathf.Abs(measured - atLine) <= 1f);
                    if (shot || travel < 0f) continue;
                    shot = true;
                    // Back in front of the gantry while the result card is still up.
                    yield return Place(trap.data.s - 34f, 1f);
                    yield return Shot("play_trap.png");
                    Rect card = hud.Panel.Covered;
                    int through = 0;
                    foreach (Rect label in hud.Markers.ShownLabels())
                        if (card.Overlaps(ScreenRect(label))) through++;
                    Result("No world label under the result card", "0", $"{through}, card up {hud.Panel.CardVisible}",
                        hud.Panel.CardVisible && through == 0);
                }
        }

        /// <summary>From a marker area rect (canvas units, centre origin) to screen pixels.</summary>
        Rect ScreenRect(Rect r)
        {
            float k = hud.Canvas.scaleFactor;
            return new Rect(new Vector2(Screen.width, Screen.height) * 0.5f + r.position * k, r.size * k);
        }

        // ---------------------------------------------------------------- drift

        IEnumerator Drifts()
        {
            DriftZone zone = events.Zones[0];
            DriftScorer score = events.Scorer;

            results.Clear();
            float from = zone.data.sStart - 40f, most = 0f;
            bool entered = false;
            yield return Place(from, 1f);
            yield return Drive(from, 1f, 260f, 11f, s =>
            {
                entered |= events.ActiveZone == zone;
                most = Mathf.Max(most, score.Current + score.Banked);
            });
            Result("Drift: straight driving scores nothing", "0 points", $"entered {entered}, {F(most)} points", entered && most == 0f);

            float best = 0f, multiplier = 1f;
            bool shot = false;
            int frame = 0;
            results.Clear();
            yield return DriftThrough(zone, 18f, 15f, 0.45f, () =>
            {
                best = Mathf.Max(best, score.Current + score.Banked);
                multiplier = Mathf.Max(multiplier, score.Multiplier);
                if (!shot && score.Current > 150f && ++frame > 20) { shot = true; StartCoroutine(Shot("play_drift.png")); }
            });
            Result("Drift: scripted drift scores", "> 0 points", $"{F(best, 0)} points", best > 0f);
            Result("Drift: multiplier rises", "> x1, <= x4", $"x{F(multiplier, 2)}", multiplier > 1.05f && multiplier <= 4f);

            // A wall put in front of the car while a drift is running.
            float lost = -1f, bankedBefore = 0f;
            GameObject wall = null;
            int since = 0;
            yield return DriftThrough(zone, 18f, 15f, 0.45f, () =>
            {
                if (wall == null && lost < 0f && score.Current > 60f)
                {
                    bankedBefore = score.Banked;
                    lost = 0f;
                    wall = new GameObject("TestWall", typeof(BoxCollider));
                    Vector3 way = Vector3.ProjectOnPlane(car.Body.linearVelocity, Vector3.up).normalized;
                    wall.transform.SetPositionAndRotation(car.Body.position + way * 6f + Vector3.up, Quaternion.LookRotation(way));
                    wall.GetComponent<BoxCollider>().size = new Vector3(14f, 4f, 0.6f);
                }
                if (wall != null && ++since == 40)
                {
                    lost = score.Current <= 1f && score.Banked <= bankedBefore + 1f ? 1f : -2f;
                    Destroy(wall);
                }
            });
            if (wall != null) Destroy(wall);
            Result("Drift: unbanked points lost on a crash", "current 0, bank unchanged",
                lost == 1f ? "lost" : lost == -2f ? $"kept (current {F(score.Current)})" : "no drift to crash", lost == 1f);

            // The rules on their own: grace over a transition, then banking.
            var rules = new DriftScorer();
            for (int i = 0; i < 100; i++) rules.Tick(0.02f, 30f, 80f, true);
            float running = rules.Current;
            for (int i = 0; i < 45; i++) rules.Tick(0.02f, 3f, 80f, true);
            bool survived = rules.Current == running && rules.Multiplier > 2f;
            for (int i = 0; i < 10; i++) rules.Tick(0.02f, 3f, 80f, true);
            Result("Drift: survives 0.9 s transition, banks after 1 s", "yes", $"survived {survived}, banked {F(rules.Banked, 0)}",
                survived && Mathf.Approximately(rules.Banked, running) && rules.Current == 0f);
        }

        // ---------------------------------------------------------------- sprints

        /// <summary>Starts the sprint and lets the driver finish it. Returns through RaceSeconds.</summary>
        IEnumerator Race(Sprint sprint, Action eachStep = null)
        {
            results.Clear();
            events.Begin(sprint);
            input.SetOverride(1f, 0f, 0f, false);
            while (events.State == SprintState.Countdown) yield return step;
            float s = sprint.data.sStart - 3.5f, stuck = 0f;
            while (events.State == SprintState.Running)
            {
                s = map.Nearest(car.Body.position, s, 12f);
                Follow(s, 1f, Limit(s));
                yield return step;
                eachStep?.Invoke();
                stuck = car.Speed > 2f ? 0f : stuck + Time.fixedDeltaTime;
                if (stuck > 6f) throw new Exception($"car stuck at {car.Body.position.ToString("F0")}");
            }
        }

        IEnumerator SprintRun(Sprint sprint)
        {
            bool shot = false;
            int passed = 0;
            yield return Race(sprint, () =>
            {
                passed = Mathf.Max(passed, events.NextCheckpoint);
                if (!shot && events.NextCheckpoint == 2) { shot = true; StartCoroutine(Shot("play_sprint.png")); }
            });
            bool done = results.Count > 0 && results[results.Count - 1].isSprint;
            Result($"{sprint.data.title}: autopilot finishes", "all checkpoints",
                done ? $"{results[results.Count - 1].value}, medal {results[results.Count - 1].stars}" : $"not finished, {passed} passed", done);
            if (!done) yield break;
            input.SetOverride(0f, 0.6f, 0f, false);
            for (int i = 0; i < 40; i++) yield return step;
            yield return Shot("play_result.png");
        }

        IEnumerator SprintControls()
        {
            Sprint sprint = events.Sprints[1];
            events.Begin(sprint);
            input.SetOverride(1f, 0f, 0f, false);
            for (int i = 0; i < 100; i++) yield return step;
            float crept = Vector3.Distance(car.Body.position, sprint.startPoint.position);
            Result("Sprint: countdown holds the car", "< 0.5 m", $"{F(crept, 2)} m, rpm {F(car.Rpm, 0)}", crept < 0.5f);
            while (events.State == SprintState.Countdown) yield return step;

            // Jump to just before the second checkpoint and drive through it.
            float second = sprint.data.sStart + sprint.checkpointDistances[1];
            yield return Place(second - 25f, 1f);
            yield return Drive(second - 25f, 1f, 90f, 20f);
            Result("Sprint: skipped checkpoint not accepted", "next stays 1, missed shown",
                $"next {events.NextCheckpoint + 1}, missed {events.Missed}", events.NextCheckpoint == 0 && events.Missed);

            float timeBefore = events.RaceTime;
            events.Restart();
            yield return step;
            Result("Sprint: restart", "countdown, time 0, at start",
                $"{events.State}, time {F(events.RaceTime, 2)} (was {F(timeBefore, 2)}), {F(Vector3.Distance(car.Body.position, sprint.startPoint.position), 2)} m",
                events.State == SprintState.Countdown && events.RaceTime == 0f && Vector3.Distance(car.Body.position, sprint.startPoint.position) < 1f);

            while (events.State == SprintState.Countdown) yield return step;
            car.ResetVehicle();
            for (int i = 0; i < 20; i++) yield return step;
            bool kept = events.State == SprintState.Running;
            events.Quit();
            yield return step;
            Result("Sprint: reset keeps the race, quit ends it", "running, then idle and unlocked",
                $"after reset running {kept}, after quit {events.State}, locked {input.Locked}",
                kept && events.State == SprintState.Idle && !input.Locked && car.Body.constraints == RigidbodyConstraints.None);
        }

        // ---------------------------------------------------------------- save file

        IEnumerator SaveFile()
        {
            yield return null;
            string path = TempSave("save");
            var fresh = new SaveData(path);
            Result("Save: missing file", "empty, no error", $"record {(fresh.Get("a") == null ? "none" : "present")}", fresh.Get("a") == null && !fresh.WasDamaged);
            bool first = fresh.Submit("a", 100f, 2, false);
            bool worse = fresh.Submit("a", 90f, 1, false);
            fresh.Submit("race", 80f, 1, true, new[] { 40f, 80f });
            var again = new SaveData(path);
            SaveData.Record a = again.Get("a"), race = again.Get("race");
            Result("Save: reload", "best kept, stars kept", $"a {a?.best}/{a?.stars}, race {race?.best}, splits {race?.splits?.Length}",
                first && !worse && a != null && a.best == 100f && a.stars == 2 && race != null && race.splits.Length == 2);
            foreach (string bad in new[] { "{{{ not json", "", "{\"version\":99,\"records\":[]}" })
            {
                File.WriteAllText(path, bad);
                var damaged = new SaveData(path);
                bool ok = damaged.WasDamaged && damaged.Get("a") == null && damaged.Submit("a", 1f, 0, false)
                    && new SaveData(path).Get("a") != null;
                Result($"Save: damaged file '{bad}'", "starts fresh and saves", ok ? "recovered" : "not recovered", ok);
            }
            File.Delete(path + ".damaged");
            File.Delete(path);
        }

        // ---------------------------------------------------------------- placement

        IEnumerator RoadClear()
        {
            yield return null;
            int checkedCount = 0, bad = 0;
            string last = "";
            Transform root = events.transform.parent;
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                Bounds b = renderer.bounds;
                float road = map.Loop.points[0].y;
                float s = map.Nearest(b.center, map.Length * 0.5f, map.Length * 0.5f);
                road = map.At(s).y;
                if (b.min.y > road + 4.5f) continue;   // overhead beams and cameras
                checkedCount++;
                foreach (float x in new[] { b.min.x, b.center.x, b.max.x })
                    foreach (float z in new[] { b.min.z, b.center.z, b.max.z })
                        if (map.OffRoad(new Vector3(x, b.center.y, z)) <= 0f)
                        {
                            bad++;
                            last = $"{renderer.transform.parent.name}/{renderer.name} at {b.center.ToString("F0")}";
                        }
            }
            Result("No event object on a road", "0 overlaps", $"{bad} of {checkedCount} objects {last}", bad == 0);
        }

        // ---------------------------------------------------------------- frame rate

        IEnumerator FrameRate()
        {
            Time.timeScale = 1f;
            int vSync = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            // An unfocused Editor is throttled to about 10 FPS, so wait for it to come to the front.
            for (float until = Time.realtimeSinceStartup + 90f;
                 !UnityEditorInternal.InternalEditorUtility.isApplicationActive && Time.realtimeSinceStartup < until;)
                yield return null;
            foreach (var place in new[] { ("city", 7200f), ("highway", 300f), ("pass", 2400f) })
            {
                yield return Place(place.Item2, 1f);
                float s = place.Item2, seconds = 0f, worst = 0f;
                int frames = -30;
                bool focused = true;
                while (seconds < 8f)
                {
                    s = map.Nearest(car.Body.position, s, 30f);
                    Follow(s, 1f, Mathf.Min(30f, Limit(s)));
                    yield return null;
                    if (++frames <= 0) continue;
                    seconds += Time.unscaledDeltaTime;
                    worst = Mathf.Max(worst, Time.unscaledDeltaTime);
                    focused &= UnityEditorInternal.InternalEditorUtility.isApplicationActive;
                }
                float fps = frames / seconds;
                string measured = $"{F(fps)} FPS average, worst frame {F(worst * 1000f)} ms, {Screen.width}x{Screen.height}";
                if (focused) Result($"Frame rate with HUD, {place.Item1}", $">= {TargetFps} FPS", measured, fps >= TargetFps);
                else rows.Add($"Frame rate with HUD, {place.Item1} | >= {TargetFps} FPS | NOT TESTED (editor lost focus; {measured}) | -");
            }
            QualitySettings.vSyncCount = vSync;
            Application.targetFrameRate = target;
        }

        // ---------------------------------------------------------------- calibration

        IEnumerator Measure()
        {
            Time.timeScale = FastTimeScale;
            yield return step;
            BuildSpeedLimits();
            foreach (DriftZone zone in events.Zones)
            {
                float best = 0f;
                foreach (float cruise in new[] { 18f, 22f, 26f })
                    foreach (float corner in new[] { 15f, 30f })
                    {
                        results.Clear();
                        yield return Guard($"{zone.data.title} cruise {cruise} m/s, corners over {corner}",
                            DriftThrough(zone, cruise, corner, 0.45f));
                        float points = results.Count > 0 ? results[results.Count - 1].number : 0f;
                        best = Mathf.Max(best, points);
                        Log($"  banked {F(points, 0)} points");
                    }
                if (best <= 0f) { Log($"{zone.data.title}: no run scored, stars unchanged"); continue; }
                zone.data.stars = new[] { Round(best * 0.35f), Round(best * 0.65f), Round(best) };
                EditorUtility.SetDirty(zone.data);
                Log($"STARS {zone.data.title}: {zone.data.stars[0]} / {zone.data.stars[1]} / {zone.data.stars[2]} (best scripted run {F(best, 0)})");
            }
            foreach (Sprint sprint in events.Sprints)
            {
                float best = float.MaxValue;
                for (int run = 1; run <= 3; run++)
                {
                    events.UseRecords(TempSave("run"));
                    results.Clear();
                    yield return Guard($"{sprint.data.title} run {run}", Race(sprint));
                    if (results.Count == 0 || !results[results.Count - 1].isSprint) continue;
                    float time = results[results.Count - 1].number;
                    best = Mathf.Min(best, time);
                    Log($"  run {run}: {EventManager.FormatTime(time)}");
                }
                if (best == float.MaxValue) { Log($"{sprint.data.title}: never finished, medals unchanged"); continue; }
                sprint.data.bronze = Mathf.Round(best * 1.10f);
                sprint.data.silver = Mathf.Round(best * 0.95f);
                sprint.data.gold = Mathf.Round(best * 0.82f);
                EditorUtility.SetDirty(sprint.data);
                Log($"MEDALS {sprint.data.title}: bronze {sprint.data.bronze} / silver {sprint.data.silver} / gold {sprint.data.gold} s (autopilot best {F(best, 2)})");
            }
            AssetDatabase.SaveAssets();
            Finish();
        }

        static float Round(float points) => Mathf.Max(100f, Mathf.Round(points / 100f) * 100f);
    }
}
#endif

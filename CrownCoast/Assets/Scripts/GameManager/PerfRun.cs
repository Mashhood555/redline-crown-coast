using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Redline.Events;
using Redline.Police;
using Redline.Racing;
using Redline.UI;
using Redline.Vehicle;
using Redline.World;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering.Universal;

namespace Redline.Dev
{
    /// <summary>
    /// Performance and stability measurements, started only from the command line:
    ///   -redlinePerf race|cost|soak -redlineOut folder [-redlineLevels 0,1] [-redlineMinutes 30]
    /// race: a 6-car Crown Loop race, frame rate cap off, Day, Sunset and Night.
    /// cost: one frozen race frame with each effect switched off alone.
    /// soak: races, drift battle, police chase, free roam and time of day without a break.
    /// Uses a temporary save file, never the player's records.
    /// </summary>
    public class PerfRun : MonoBehaviour
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        VehicleController car;
        VehicleInput input;
        VehicleCamera follow;
        Camera cam;
        EventManager events;
        RaceManager races;
        DriftEventManager drift;
        PoliceManager police;
        GameMenu menu;
        Atmosphere atmosphere;
        Terrain terrain;

        string folder, report;
        int[] levels = { 0, 1 };
        float minutes = 30f;
        int errors;

        // One measurement window. Preallocated, so that measuring does not itself create garbage.
        readonly float[] frames = new float[120000];
        readonly float[] sorted = new float[120000];
        readonly FrameTiming[] timing = new FrameTiming[1];
        int count, timed;
        double cpu, render, gpu, garbage, draws;
        ProfilerRecorder garbageRecorder, drawRecorder, shaderRecorder;
        long shaders;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            string[] args = Environment.GetCommandLineArgs();
            string Arg(string name)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            }
            if (Arg("-redlinePerf") == null || Arg("-redlineOut") == null) return;
            var run = Run(Arg("-redlinePerf"), Arg("-redlineOut"));
            if (Arg("-redlineLevels") != null) run.levels = Array.ConvertAll(Arg("-redlineLevels").Split(','), int.Parse);
            if (Arg("-redlineMinutes") != null) run.minutes = float.Parse(Arg("-redlineMinutes"), Inv);
        }

        /// <summary>Starts a run in the loaded scene. Also used from the Editor.</summary>
        public static PerfRun Run(string mode, string folder, float minutes = 30f)
        {
            var run = new GameObject("PerfRun").AddComponent<PerfRun>();
            run.folder = folder;
            run.minutes = minutes;
            Directory.CreateDirectory(folder);
            run.report = Path.Combine(folder, "perf_" + mode + ".txt");
            File.WriteAllText(run.report, "");
            run.StartCoroutine(run.RunAll(mode));
            return run;
        }

        void Line(string text) => File.AppendAllText(report, text + "\n");
        static string F(double v, string format = "F1") => v.ToString(format, Inv);

        T Find<T>() where T : Component
        {
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null) return found;
            }
            return null;
        }

        void OnLog(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (++errors <= 20) Line("CONSOLE " + message + "\n" + stack);
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            garbageRecorder.Dispose();
            drawRecorder.Dispose();
            shaderRecorder.Dispose();
        }

        IEnumerator RunAll(string mode)
        {
            Application.runInBackground = true;
            Application.logMessageReceived += OnLog;
            yield return null;
            car = Find<VehicleController>();
            events = Find<EventManager>();
            races = Find<RaceManager>();
            drift = Find<DriftEventManager>();
            police = Find<PoliceManager>();
            menu = Find<GameMenu>();
            atmosphere = Find<Atmosphere>();
            follow = Find<VehicleCamera>();
            terrain = Find<Terrain>();
            cam = follow.GetComponent<Camera>();
            input = car.GetComponent<VehicleInput>();

            string save = Path.Combine(Application.temporaryCachePath, "redline_perf.json");
            File.Delete(save);
            events.UseRecords(save);
            events.Records.Settings.fullScreen = false;     // measurements are always at 1920 x 1080
            menu.Drive();
            yield return null;
#if !UNITY_EDITOR
            Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
#endif
            garbageRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            drawRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            shaderRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Shader.CreateGPUProgram");
            yield return new WaitForSecondsRealtime(4f);
            Line($"INFO device={SystemInfo.graphicsDeviceName} screen={Screen.width}x{Screen.height} debugBuild={Debug.isDebugBuild}");

            if (mode == "cost") yield return Cost();
            else if (mode == "soak") yield return Soak();
            else yield return Races();

            Line($"console errors {errors}");
            Line("DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void Look(TimeOfDay time, int level)
        {
            events.Records.Settings.timeOfDay = (int)time;
            events.Records.Settings.quality = level;
            atmosphere.Apply(time);
            atmosphere.SetLevel((GraphicsLevel)level);
        }

        // The cap is off for measuring; the menu may have switched it on again.
        void Uncap()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
        }

        void ResetWindow()
        {
            count = timed = 0;
            cpu = render = gpu = garbage = draws = 0;
            shaders = 0;
        }

        void Sample()
        {
            if (count < frames.Length) frames[count++] = Time.unscaledDeltaTime * 1000f;
            if (garbageRecorder.Valid) garbage += garbageRecorder.LastValue;
            if (drawRecorder.Valid) draws += drawRecorder.LastValue;
            if (shaderRecorder.Valid) shaders += shaderRecorder.LastValue > 0 ? 1 : 0;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) == 0 || timing[0].gpuFrameTime <= 0) return;
            cpu += timing[0].cpuMainThreadFrameTime;
            render += timing[0].cpuRenderThreadFrameTime;
            gpu += timing[0].gpuFrameTime;
            timed++;
        }

        /// <summary>Average frames a second, the same over the slowest 1 % of frames, and the worst frame in ms.</summary>
        void Rates(out float average, out float low, out float worst)
        {
            Array.Copy(frames, sorted, count);
            Array.Sort(sorted, 0, count);
            double sum = 0, slow = 0;
            for (int i = 0; i < count; i++) sum += sorted[i];
            int n = Mathf.Max(1, count / 100);
            for (int i = count - n; i < count; i++) slow += sorted[i];
            average = (float)(1000.0 * count / sum);
            low = (float)(1000.0 * n / slow);
            worst = sorted[count - 1];
        }

        string Summary()
        {
            Rates(out float average, out float low, out float worst);
            string split = timed > 0 ? $"cpu {F(cpu / timed)} render {F(render / timed)} gpu {F(gpu / timed)} ms" : "cpu/gpu n/a";
            return $"{Screen.width}x{Screen.height} | fps {F(average)} | low1% {F(low)} | worst {F(worst)} ms | {split} | draws {F(draws / count, "F0")} | " +
                   $"garbage {F(garbage / count, "F0")} B/frame | shader compiles {shaders} | {Memory()} | {count} frames";
        }

        static string Memory() =>
            $"mem unity {Profiler.GetTotalReservedMemoryLong() >> 20} MB gfx {Profiler.GetAllocatedMemoryForGraphicsDriver() >> 20} MB " +
            $"mono {Profiler.GetMonoUsedSizeLong() >> 20} MB";

        IEnumerator Measure(float seconds)
        {
            ResetWindow();
            bool focused = true;
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end)
            {
                yield return null;
                Sample();
                focused &= Application.isFocused;
            }
            if (!focused && !Application.isEditor) Line("NOTE the window lost focus during the next measurement");
        }

        IEnumerator StartCrownLoop()
        {
            races.AutoDrive = true;
            if (police != null) police.PatrolsOff = true;
            menu.StartRace(0, RaceMode.Race, Difficulty.Normal);
            Uncap();
            while (races.State == RaceState.Countdown) yield return null;
        }

        IEnumerator Races()
        {
            foreach (int level in levels)
            foreach (TimeOfDay time in new[] { TimeOfDay.Day, TimeOfDay.Sunset, TimeOfDay.Night })
            {
                Look(time, level);
                yield return StartCrownLoop();
                Look(time, level);
                yield return Measure(60f);
                Line($"{(GraphicsLevel)level} {time} | {races.Racers.Count} cars | {Summary()}");
                races.Quit();
                yield return new WaitForSecondsRealtime(3f);
            }
        }

        IEnumerator Cost()
        {
            var pipeline = UniversalRenderPipeline.asset;
            var data = cam.GetUniversalAdditionalCameraData();
            var lamps = new List<Light>();
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            foreach (Light light in root.GetComponentsInChildren<Light>(true))
                if (light.name.StartsWith("Lamp")) lamps.Add(light);
            var sea = new List<Renderer>();
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                if (r.name == "Sea") sea.Add(r);

            Action Feature(string name)
            {
                var changed = new List<ScriptableRendererFeature>();
                foreach (ScriptableRendererData renderer in pipeline.rendererDataList)
                foreach (ScriptableRendererFeature f in renderer.rendererFeatures)
                    if (f != null && f.name == name && f.isActive) { f.SetActive(false); changed.Add(f); }
                return () => changed.ForEach(f => f.SetActive(true));
            }
            Action Shadows() { float d = pipeline.shadowDistance; pipeline.shadowDistance = 0f; return () => pipeline.shadowDistance = d; }
            Action Grass() { float d = terrain.detailObjectDistance; terrain.detailObjectDistance = 0f; return () => terrain.detailObjectDistance = d; }
            Action Trees() { float d = terrain.treeDistance; terrain.treeDistance = 0f; return () => terrain.treeDistance = d; }
            Action Sea() { sea.ForEach(r => r.enabled = false); return () => sea.ForEach(r => r.enabled = true); }
            Action Post() { data.renderPostProcessing = false; return () => data.renderPostProcessing = true; }
            Action Lamps()
            {
                atmosphere.enabled = false;       // it would switch them on again
                lamps.ForEach(l => l.enabled = false);
                return () => atmosphere.enabled = true;
            }

            var effects = new (string name, Func<Action> off)[]
            {
                ("everything on", () => () => { }),
                ("Surface Cache GI off", () => Feature("SurfaceCacheGI")),
                ("reflections (SSR) off", () => Feature("ScreenSpaceReflection")),
                ("ambient occlusion off", () => Feature("ScreenSpaceAmbientOcclusion")),
                ("shadows off", Shadows), ("grass off", Grass), ("trees off", Trees), ("sea off", Sea),
                ("post-processing off", Post), ("street lamps off", Lamps),
                ("everything on, again", () => () => { }),
            };

            int level = levels[levels.Length - 1];
            foreach (TimeOfDay time in new[] { TimeOfDay.Day, TimeOfDay.Night })
            {
                Look(time, level);
                yield return StartCrownLoop();
                Look(time, level);
                yield return new WaitForSecondsRealtime(12f);
                Time.timeScale = 0f;                    // every effect is measured on the same frame
                yield return new WaitForSecondsRealtime(3f);
                foreach (var effect in effects)
                {
                    if (time == TimeOfDay.Day && effect.name == "street lamps off") continue;
                    if (time == TimeOfDay.Night && effect.name != "street lamps off" && !effect.name.StartsWith("everything")) continue;
                    Action restore = effect.off();
                    Uncap();
                    yield return new WaitForSecondsRealtime(2f);
                    yield return Measure(6f);
                    Line($"{(GraphicsLevel)level} {time} | {effect.name} | {Summary()}");
                    restore();
                }
                Time.timeScale = 1f;
                races.Quit();
                yield return new WaitForSecondsRealtime(3f);
            }
        }

        // ---------------------------------------------------------------- stability

        float road;
        float stuck;

        // A plain road follower for free roam and the police chase.
        void Pilot()
        {
            RoadMap map = events.Map;
            road = map.Nearest(car.Body.position, road, 80f);
            Vector3 aim = car.transform.InverseTransformPoint(map.At(road + 12f + car.Speed * 0.6f));
            float steer = Mathf.Clamp(Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg / 25f, -1f, 1f);
            bool fast = car.SpeedKmh > (Mathf.Abs(steer) > 0.35f ? 60f : 110f);
            input.SetOverride(fast ? 0f : 0.8f, car.SpeedKmh > 125f ? 0.5f : 0f, steer, false);
            stuck = car.Speed < 1f ? stuck + Time.deltaTime : 0f;
            if (stuck > 4f) PutOnRoad(road + 15f);
        }

        void PutOnRoad(float s)
        {
            road = s;
            stuck = 0f;
            car.Teleport(events.Map.At(s) + Vector3.up * 0.1f, Quaternion.LookRotation(events.Map.Direction(s)));
        }

        IEnumerator Soak()
        {
            string[] names = { "Crown Loop race", "drift battle", "police chase", "free roam", "City race", "Mountain race" };
            int level = levels[0];
            float started = Time.realtimeSinceStartup;
            float minuteEnd = started + 60f;
            int minute = 1, freezes = 0;
            ResetWindow();
            for (int step = 0; Time.realtimeSinceStartup - started < minutes * 60f; step++)
            {
                int activity = step % names.Length;
                var time = (TimeOfDay)((step + step / names.Length) % 3);
                input.ClearOverride();
                if (races != null) races.Quit();
                if (drift != null) drift.Quit();
                if (police != null) police.QuitChase();
                yield return null;
                Look(time, level);
                police.PatrolsOff = activity != 2;
                bool pilot = false;
                if (activity == 0) { races.AutoDrive = true; menu.StartRace(0, RaceMode.Race, Difficulty.Normal); }
                else if (activity == 1) { drift.AutoDrive = true; drift.Begin(0, DriftKind.Battle, Difficulty.Normal); menu.Drive(); }
                else if (activity == 4) { races.AutoDrive = true; menu.StartRace(1, RaceMode.Race, Difficulty.Normal); }
                else if (activity == 5) { races.AutoDrive = true; menu.StartRace(2, RaceMode.Race, Difficulty.Normal); }
                else
                {
                    pilot = true;
                    PutOnRoad(700f * step % events.Map.Loop.points.Length);
                    if (activity == 2) police.StartChase();
                }
                Uncap();
                Line($"ACTIVITY t={F((Time.realtimeSinceStartup - started) / 60f)} min: {names[activity]}, {time}");

                float until = Time.realtimeSinceStartup + 80f;
                float settle = Time.realtimeSinceStartup + 2f;       // loading the activity
                while (Time.realtimeSinceStartup < until)
                {
                    yield return null;
                    if (pilot) Pilot();
                    if (activity == 2 && police.State != ChaseState.Chasing && until - Time.realtimeSinceStartup > 20f)
                    {
                        police.QuitChase();
                        police.StartChase();
                    }
                    if (menu.IsOpen) menu.Drive();                    // result pages pause the game
                    if (Time.realtimeSinceStartup > settle)
                    {
                        Sample();
                        if (Time.unscaledDeltaTime > 0.5f)
                        {
                            freezes++;
                            Line($"FREEZE {F(Time.unscaledDeltaTime, "F2")} s during {names[activity]}");
                        }
                    }
                    if (Time.realtimeSinceStartup >= minuteEnd && count > 0)
                    {
                        Line($"MINUTE {minute++} | {Summary()}");
                        ResetWindow();
                        minuteEnd += 60f;
                    }
                }
            }
            if (count > 0) Line($"MINUTE {minute} | {Summary()}");
            input.ClearOverride();
            Line($"freezes over 0.5 s outside loading: {freezes}");
        }
    }
}

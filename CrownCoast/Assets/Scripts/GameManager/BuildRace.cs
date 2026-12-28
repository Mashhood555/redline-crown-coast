#if DEBUG || UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Redline.Events;
using Redline.Racing;
using Redline.UI;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Redline.Dev
{
    /// <summary>
    /// Development builds only: one City Circuit race with the computer driving the player's car.
    ///   -redlineRace folder -redlinePhase 1|2 -redlineSave file
    /// Phase 2 is a second launch with the same save file, to see that the race result came back.
    /// </summary>
    public class BuildRace : MonoBehaviour
    {
        string outDir, phase;
        GameMenu menu;
        RaceManager races;
        EventManager events;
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
            if (Arg("-redlineRace") == null || Arg("-redlineSave") == null) return;
            var check = new GameObject("BuildRace").AddComponent<BuildRace>();
            check.outDir = Arg("-redlineRace");
            check.phase = Arg("-redlinePhase") ?? "1";
        }

        void Line(string text) => File.AppendAllText(Path.Combine(outDir, "race_check.txt"), text + "\n");
        static string F(float v) => v.ToString("F1", CultureInfo.InvariantCulture);

        void CountErrors(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            errors++;
            Line("  CONSOLE " + message + "\n" + stack);
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;
            Directory.CreateDirectory(outDir);
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (menu == null) menu = root.GetComponentInChildren<GameMenu>();
                if (races == null) races = root.GetComponentInChildren<RaceManager>();
                if (events == null) events = root.GetComponentInChildren<EventManager>();
            }
            yield return new WaitForSecondsRealtime(3f);
            var pipeline = UniversalRenderPipeline.asset;
            string id = RaceManager.RecordId(races.Routes[1], RaceMode.Race, Difficulty.Normal);
            string expectedFile = Path.Combine(outDir, "race_expected.txt");

            if (phase == "2")
            {
                SaveData.RaceRecord kept = events.Records.GetRace(id);
                string expected = File.ReadAllText(expectedFile);
                string found = kept == null ? "none" : $"{kept.position} {F(kept.time)}";
                Line($"{(found == expected ? "PASS" : "FAIL")} | race result kept after restart | {found}, was {expected}");
            }
            else
            {
                Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                bool ready = false;
                races.ResultReady += () => ready = true;
                races.AutoDrive = true;
                menu.Drive();
                menu.StartRace(1, RaceMode.Race, Difficulty.Normal);
                yield return new WaitForSecondsRealtime(5f);

                int frames = 0, focusedFrames = 0;
                float seconds = 0f;
                while (seconds < 20f)
                {
                    yield return null;
                    frames++;
                    if (Application.isFocused) focusedFrames++;
                    seconds += Time.unscaledDeltaTime;
                    if (seconds > 4f && !File.Exists(Path.Combine(outDir, "build_race.png"))) yield return Shot("build_race.png");
                }
                Line($"INFO | frame rate, 6 cars in the city | {F(frames / seconds)} FPS at {Screen.width}x{Screen.height}, " +
                     $"focused {focusedFrames}/{frames} frames, SRP Batcher {(pipeline.useSRPBatcher ? "ON" : "off")}");

                Time.timeScale = 3f;
                while (!ready && races.RaceTime < 400f) yield return null;
                Time.timeScale = 1f;
                yield return new WaitForSecondsRealtime(2f);
                yield return Shot("build_race_result.png");
                SaveData.RaceRecord record = events.Records.GetRace(id);
                Line($"{(ready && record != null ? "PASS" : "FAIL")} | race finished and saved | place {races.PlayerPosition}, " +
                     (record == null ? "not saved" : F(record.time) + " s"));
                if (record != null) File.WriteAllText(expectedFile, $"{record.position} {F(record.time)}");
                menu.Continue();
                yield return new WaitForSecondsRealtime(1f);
            }
            Line($"phase {phase}: console errors {errors}");
            Line($"phase {phase}: DONE");
            Application.Quit();
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(outDir, name), shot.EncodeToPNG());
            Destroy(shot);
        }
    }
}
#endif

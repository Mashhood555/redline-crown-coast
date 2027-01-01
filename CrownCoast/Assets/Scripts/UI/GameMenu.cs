using System;
using System.Collections.Generic;
using Redline.Events;
using Redline.Police;
using Redline.Racing;
using Redline.Vehicle;
using Redline.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Redline.UI
{
    public enum MenuPage { None, Main, Pause, Events, Settings, Controls, Credits, ConfirmReset, Races, Result, Drift, DriftResult, ChaseResult, Photo }

    /// <summary>
    /// Main menu, pause menu and their pages, built in code in the HUD's style. While a page is open no input
    /// reaches the car; pausing stops game time and all world sound. Works with mouse, keyboard and gamepad.
    /// </summary>
    [DefaultExecutionOrder(105)]   // after VehicleCamera, which it replaces on the main menu
    public partial class GameMenu : MonoBehaviour
    {
        const float GoThereRunUp = 150f;       // metres before the event
        const float OrbitSpeed = 6f;           // degrees per second
        const float OrbitRadius = 6.5f, OrbitHeight = 1.7f, OrbitFov = 50f;

        [SerializeField] EventManager events;
        [SerializeField] Hud hud;
        [SerializeField] Camera view;
        [SerializeField] TMP_FontAsset font;
        [Tooltip("A copy of ASSET_CREDITS.md, made by REDLINE/Build Events.")]
        [SerializeField] TextAsset credits;
        [SerializeField] RaceManager races;

        int raceRoute, shownResults;
        bool racePolice;
        RaceMode raceMode;
        Difficulty raceDifficulty = Difficulty.Normal;
        Texture2D[] routeMaps;

        VehicleController car;
        VehicleInput input;
        VehicleCamera follow;
        GameObject canvas, dim;
        RectTransform content;
        InputAction pause, back;
        SaveData applied;
        Vector3 startPosition;
        Quaternion startRotation;
        MenuPage root = MenuPage.Main;         // where Back returns to: the main or the pause menu
        float orbit = 150f;
        bool skipMainMenu, started;
        readonly List<Selectable> selectables = new List<Selectable>();

        public MenuPage Page { get; private set; }
        public bool IsOpen => Page != MenuPage.None;
        /// <summary>The controls of the open page in order, for the tests.</summary>
        public IReadOnlyList<Selectable> Controls => selectables;

        /// <summary>Goes straight to driving; used by tests and development checks, also before Start.</summary>
        public void Drive()
        {
            if (!started) { skipMainMenu = true; return; }
            Close();
        }

        void OnEnable()
        {
            car = events.Car;
            input = events.Input;
            follow = view.GetComponent<VehicleCamera>();
            if (pause == null)
            {
                pause = new InputAction("Pause", InputActionType.Button);
                pause.AddBinding("<Keyboard>/escape");
                pause.AddBinding("<Gamepad>/start");
                back = new InputAction("Back", InputActionType.Button);
                back.AddBinding("<Keyboard>/escape");
                back.AddBinding("<Gamepad>/buttonEast");
            }
            pause.Enable();
            back.Enable();
            if (races != null)
            {
                races.ResultReady += ShowResult;
                races.Requested += ShowRaces;
            }
            if (drift != null) drift.ResultReady += ShowDriftResult;
            if (police != null) police.ResultReady += ShowChaseResult;
            // A script reload in Play Mode drops the buttons' click handlers: build the open page again.
            if (started && IsOpen) Open(Page);
        }

        void OnDisable()
        {
            pause.Disable();
            back.Disable();
            if (races != null)
            {
                races.ResultReady -= ShowResult;
                races.Requested -= ShowRaces;
            }
            if (drift != null) drift.ResultReady -= ShowDriftResult;
            if (police != null) police.ResultReady -= ShowChaseResult;
        }

        void OnDestroy()
        {
            pause?.Dispose();
            back?.Dispose();
            if (routeMaps != null)
                foreach (Texture2D map in routeMaps) if (map != null) Destroy(map);
            if (driftMaps != null)
                foreach (Texture2D map in driftMaps) if (map != null) Destroy(map);
            Time.timeScale = 1f;
            AudioListener.pause = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void Start()
        {
            startPosition = car.transform.position;
            startRotation = car.transform.rotation;
            Build();
            ApplySettings();
            started = true;
#if DEBUG || UNITY_EDITOR
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-redlineShots") >= 0) skipMainMenu = true;
#endif
            if (skipMainMenu) Close();
            else Open(MenuPage.Main);
        }

        void Build()
        {
            canvas = new GameObject("MenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.transform.SetParent(transform, false);
            var c = canvas.GetComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 10;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var shade = UiKit.Centre("Dim", canvas.transform, 0f, 0f, 0f, 0f);
            shade.anchorMin = Vector2.zero;
            shade.anchorMax = Vector2.one;
            UiKit.Image(shade, null, new Color(0f, 0f, 0f, 0.55f)).raycastTarget = true;
            dim = shade.gameObject;

            if (EventSystem.current == null)
            {
                var system = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                system.transform.SetParent(transform, false);
                system.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            }
        }

        // ---------------------------------------------------------------- state

        public void Open(MenuPage page)
        {
            if (page == MenuPage.Main || page == MenuPage.Pause || page == MenuPage.Result || page == MenuPage.DriftResult
                || page == MenuPage.ChaseResult)
                root = page;
            Page = page;
            bool paused = root == MenuPage.Pause;
            Time.timeScale = paused ? 0f : 1f;
            AudioListener.pause = paused;
            input.Blocked = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            follow.enabled = root != MenuPage.Main;
            hud.Visible = false;
            canvas.SetActive(true);
            dim.SetActive(page != MenuPage.Main);
            Show(page, 0);
        }

        void Close()
        {
            EndPhoto();
            Page = MenuPage.None;
            root = MenuPage.Pause;
            canvas.SetActive(false);
            Time.timeScale = 1f;
            AudioListener.pause = false;
            input.Blocked = false;
            follow.enabled = true;
            follow.Snap();
            hud.Visible = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        void Back()
        {
            if (Page == MenuPage.Pause) Close();
            else if (Page == MenuPage.Photo)
            {
                EndPhoto();
                Open(MenuPage.Pause);
                follow.Snap();
            }
            else if (Page == MenuPage.ConfirmReset) Open(MenuPage.Settings);
            else if (Page == MenuPage.Result) Continue();
            else if (Page == MenuPage.DriftResult) QuitDrift();
            else if (Page == MenuPage.ChaseResult) QuitChase();
            else if (Page != MenuPage.Main) Open(root);
        }

        void Update()
        {
            if (applied != events.Records) ApplySettings();
            if (!IsOpen)
            {
                if (pause.WasPressedThisFrame()) Open(MenuPage.Pause);
                return;
            }
            // Rivals still on the road come in while the result list is up.
            if (Page == MenuPage.Result && shownResults != races.ResultsVersion)
            {
                EventSystem current = EventSystem.current;
                bool second = current != null && selectables.Count > 1 && current.currentSelectedGameObject == selectables[1].gameObject;
                Show(MenuPage.Result, second ? 1 : 0);
            }

            if (Page == MenuPage.Photo)
            {
                if (back.WasPressedThisFrame()) Back();
                else UpdatePhoto();
                return;
            }

            // Escape is bound to both, so one press is handled once.
            if (back.WasPressedThisFrame()) Back();
            else if (Page == MenuPage.Pause && pause.WasPressedThisFrame()) Close();

            // A click on empty space drops the selection; keyboard and gamepad need one.
            EventSystem system = EventSystem.current;
            if (IsOpen && system != null && system.currentSelectedGameObject == null && selectables.Count > 0)
                system.SetSelectedGameObject(selectables[0].gameObject);
        }

        /// <summary>On the main menu the camera slowly circles the parked car.</summary>
        void LateUpdate()
        {
            if (!IsOpen || root != MenuPage.Main) return;
            orbit += OrbitSpeed * Time.unscaledDeltaTime;
            Vector3 centre = car.transform.position + Vector3.up * 0.7f;
            Vector3 offset = Quaternion.Euler(0f, orbit, 0f) * Vector3.forward * OrbitRadius + Vector3.up * (OrbitHeight - 0.7f);
            if (Physics.SphereCast(centre + Vector3.up * 0.8f, 0.3f, offset.normalized, out RaycastHit hit, offset.magnitude, ~0,
                    QueryTriggerInteraction.Ignore) && hit.collider.attachedRigidbody != car.Body)
                offset *= hit.distance / offset.magnitude;
            Vector3 at = centre + offset;
            // The car sits right of centre, clear of the buttons on the left.
            Quaternion look = Quaternion.LookRotation(centre - at) * Quaternion.Euler(0f, -13f, 0f);
            view.transform.SetPositionAndRotation(at, look);
            view.fieldOfView = OrbitFov;
        }

        // ---------------------------------------------------------------- actions

        /// <summary>A marker in the world opens the Races page on its route.</summary>
        void ShowRaces(int route)
        {
            raceRoute = route;
            Open(MenuPage.Pause);
            Open(MenuPage.Races);
        }

        void ShowResult() => Open(MenuPage.Result);

        public void StartRace(int route, RaceMode mode, Difficulty difficulty, bool withPolice = false)
        {
            EndActivities();
            races.PoliceOn = withPolice;
            races.Begin(route, mode, difficulty);
            Close();
        }

        void RestartRace()
        {
            races.Restart();
            Close();
        }

        /// <summary>Leaves the race where the car is.</summary>
        public void Continue()
        {
            races.Quit();
            Close();
        }

        /// <summary>Races and drift events end here, before the car is moved or something else starts.</summary>
        void EndActivities()
        {
            if (races != null) races.Quit();
            if (drift != null) drift.Quit();
            if (police != null) police.QuitChase();
        }

        public void GoToStart()
        {
            EndActivities();
            events.Abandon();
            car.Teleport(startPosition, startRotation);
            Close();
        }

        /// <summary>Puts the car on the road 150 m before an event, facing it.</summary>
        public void GoThere(float eventS)
        {
            EndActivities();
            events.Abandon();
            float s = eventS - GoThereRunUp;
            car.Teleport(events.Map.At(s) + Vector3.up * 0.1f, Quaternion.LookRotation(events.Map.Direction(s)));
            Close();
        }

        void ToMainMenu()
        {
            EndActivities();
            events.Abandon();
            car.Teleport(startPosition, startRotation);
            Open(MenuPage.Main);
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void ApplySettings()
        {
            applied = events.Records;
            GameSettings s = applied.Settings;
            AudioListener.volume = s.masterVolume;
            follow.MotionBlurEnabled = s.motionBlur;
            follow.ShakeEnabled = s.cameraShake;
            Units.Mph = s.mph;
            ApplyTime();
            if (atmosphere != null && atmosphere.Level != (GraphicsLevel)s.quality) atmosphere.SetLevel((GraphicsLevel)s.quality);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = s.cap60 ? 60 : -1;
            if (Application.isEditor) return;
            Vector2Int full = FullScreenSize();
            if (s.fullScreen && (Screen.fullScreenMode != FullScreenMode.FullScreenWindow || Screen.width != full.x))
                Screen.SetResolution(full.x, full.y, FullScreenMode.FullScreenWindow);
            else if (!s.fullScreen && Screen.fullScreenMode != FullScreenMode.Windowed)
                Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
        }

        // The display's shape with about as many pixels as 1920 x 1080. A Retina panel at its own
        // size has nearly three times as many, which the GPU cannot fill fast enough or cool.
        static Vector2Int FullScreenSize()
        {
            float aspect = Display.main.systemWidth / (float)Display.main.systemHeight;
            int height = Mathf.Min(Display.main.systemHeight, Mathf.RoundToInt(Mathf.Sqrt(1920f * 1080f / aspect)));
            return new Vector2Int(Mathf.RoundToInt(height * aspect), height);
        }

        void ApplyTime()
        {
            var wanted = (TimeOfDay)events.Records.Settings.timeOfDay;
            if (atmosphere != null && atmosphere.Time != wanted) atmosphere.Apply(wanted);
        }

        void Change(Action<GameSettings> change)
        {
            change(events.Records.Settings);
            events.Records.Save();
            ApplySettings();
        }

        // ---------------------------------------------------------------- pages

        void Show(MenuPage page, int select)
        {
            if (content != null)
            {
                content.gameObject.SetActive(false);
                Destroy(content.gameObject);
            }
            selectables.Clear();
            content = UiKit.Centre(page.ToString(), canvas.transform, 0f, 0f, 1920f, 1080f);
            switch (page)
            {
                case MenuPage.Main: MainPage(); break;
                case MenuPage.Pause: PausePage(); break;
                case MenuPage.Events: EventsPage(); break;
                case MenuPage.Settings: SettingsPage(); break;
                case MenuPage.Controls: ControlsPage(); break;
                case MenuPage.Credits: CreditsPage(); break;
                case MenuPage.ConfirmReset: ConfirmPage(); break;
                case MenuPage.Races: RacesPage(); break;
                case MenuPage.Result: ResultPage(); break;
                case MenuPage.Drift: DriftPage(); break;
                case MenuPage.DriftResult: DriftResultPage(); break;
                case MenuPage.ChaseResult: ChaseResultPage(); break;
                case MenuPage.Photo: PhotoPage(); break;
            }
            if (selectables.Count == 0) return;
            GameObject first = selectables[Mathf.Clamp(select, 0, selectables.Count - 1)].gameObject;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(first);
        }

        void MainPage()
        {
            RectTransform column = UiKit.Centre("Column", content, -620f, 0f, 520f, 960f);
            UiKit.Image(column, UiKit.Rounded, UiKit.Panel);
            UiKit.Text(UiKit.Centre("Title", column, 0f, 370f, 500f, 120f), font, 100f, UiKit.White).text = "REDLINE";
            UiKit.Image(UiKit.Centre("Rule", column, 0f, 296f, 380f, 6f), null, UiKit.Red);
            var sub = UiKit.Text(UiKit.Centre("Subtitle", column, 0f, 256f, 500f, 50f), font, 36f, UiKit.Red);
            sub.text = "CROWN COAST";
            sub.characterSpacing = 12f;
            Stack(column, 150f, ("Drive", Close), ("Events", () => Open(MenuPage.Events)), ("Races", () => Open(MenuPage.Races)),
                ("Drift", () => Open(MenuPage.Drift)), ("Police Chase", StartChase), ("Settings", () => Open(MenuPage.Settings)),
                ("Controls", () => Open(MenuPage.Controls)), ("Credits", () => Open(MenuPage.Credits)), ("Quit", Quit));
        }

        void PausePage()
        {
            RectTransform panel = Panel("PAUSED", 560f, 960f);
            if (police != null && police.State != ChaseState.None)
                Stack(panel, 330f, ("Resume", Close), ("Restart chase", StartChase), ("Quit chase", QuitChase),
                    ("Photo mode", StartPhoto), ("Settings", () => Open(MenuPage.Settings)), ("Controls", () => Open(MenuPage.Controls)),
                    ("Main menu", ToMainMenu), ("Quit", Quit));
            else if (drift != null && drift.Active)
                Stack(panel, 330f, ("Resume", Close), ("Restart drift", RestartDrift), ("Quit drift", QuitDrift),
                    ("Photo mode", StartPhoto), ("Settings", () => Open(MenuPage.Settings)), ("Controls", () => Open(MenuPage.Controls)),
                    ("Main menu", ToMainMenu), ("Quit", Quit));
            else if (races != null && races.Active)
                Stack(panel, 330f, ("Resume", Close), ("Restart race", RestartRace), ("Quit race", Continue),
                    ("Photo mode", StartPhoto), ("Settings", () => Open(MenuPage.Settings)), ("Controls", () => Open(MenuPage.Controls)),
                    ("Main menu", ToMainMenu), ("Quit", Quit));
            else
                Stack(panel, 330f, ("Resume", Close), ("Go to start", GoToStart), ("Events", () => Open(MenuPage.Events)),
                    ("Races", () => Open(MenuPage.Races)), ("Drift", () => Open(MenuPage.Drift)),
                    ("Police Chase", StartChase), ("Photo mode", StartPhoto), ("Settings", () => Open(MenuPage.Settings)), ("Controls", () => Open(MenuPage.Controls)), ("Main menu", ToMainMenu), ("Quit", Quit));
        }

        void Stack(Transform parent, float top, params (string label, Action action)[] buttons)
        {
            // Long lists sit a little closer so that they stay inside the panel.
            float step = buttons.Length > 10 ? 70f : buttons.Length > 8 ? 72f : 84f, height = buttons.Length > 8 ? 62f : 68f;
            for (int i = 0; i < buttons.Length; i++)
                Button(parent, buttons[i].label, 0f, top - i * step, 380f, height, buttons[i].action);
        }

        RectTransform Panel(string heading, float width, float height)
        {
            RectTransform panel = UiKit.Centre("Panel", content, 0f, 0f, width, height);
            UiKit.Image(panel, UiKit.Rounded, UiKit.Panel);
            UiKit.Text(UiKit.Centre("Heading", panel, 0f, height * 0.5f - 56f, width - 40f, 60f), font, 46f, UiKit.White).text = heading;
            UiKit.Image(UiKit.Centre("Rule", panel, 0f, height * 0.5f - 98f, 200f, 5f), null, UiKit.Red);
            return panel;
        }

        void BackButton(RectTransform panel) =>
            Button(panel, "Back", 0f, -panel.sizeDelta.y * 0.5f + 56f, 280f, 60f, Back);

        void EventsPage()
        {
            RectTransform panel = Panel("EVENTS", 1280f, 900f);
            float y = 270f;
            foreach (SpeedTrap t in events.Traps)
                Row(panel, ref y, EventKind.Trap, t.data.title, "Speed trap", t.data.id, v => Units.Speed(v), t.data.s);
            foreach (DriftZone z in events.Zones)
                Row(panel, ref y, EventKind.Drift, z.data.title, "Drift zone", z.data.id, v => $"{v:F0} pts", z.data.sStart);
            foreach (Sprint s in events.Sprints)
                Row(panel, ref y, EventKind.Sprint, s.data.title, "Sprint", s.data.id, EventManager.FormatTime, s.data.sStart);
            BackButton(panel);
        }

        void Row(RectTransform panel, ref float y, EventKind kind, string title, string type, string id, Func<float, string> format, float s)
        {
            RectTransform row = UiKit.Centre(title, panel, 0f, y, 1200f, 70f);
            UiKit.Image(row, UiKit.Rounded, new Color(1f, 1f, 1f, 0.05f));
            UiKit.EventIcon(UiKit.Centre("Icon", row, -565f, 0f, 36f, 36f), kind);
            UiKit.Text(UiKit.Centre("Name", row, -360f, 0f, 340f, 40f), font, 28f, UiKit.White, TextAlignmentOptions.Left).text = title;
            UiKit.Text(UiKit.Centre("Type", row, -90f, 0f, 180f, 40f), font, 22f, UiKit.Dim * new Color(1f, 1f, 1f, 3f),
                TextAlignmentOptions.Left).text = type;
            SaveData.Record best = events.Records.Get(id);
            UiKit.Text(UiKit.Centre("Best", row, 90f, 0f, 180f, 40f), font, 26f, UiKit.White).text = best != null ? format(best.best) : "-";
            int stars = best != null ? best.stars : 0;
            if (kind == EventKind.Sprint)
            {
                UiKit.Image(UiKit.Centre("Medal", row, 222f, 0f, 30f, 30f), UiKit.Disc, UiKit.Medals[stars]);
                UiKit.Text(UiKit.Centre("MedalName", row, 300f, 0f, 120f, 30f), font, 20f, UiKit.White, TextAlignmentOptions.Left).text =
                    stars == 3 ? "Gold" : stars == 2 ? "Silver" : stars == 1 ? "Bronze" : "No medal";
            }
            else
                for (int i = 0; i < 3; i++)
                    UiKit.Image(UiKit.Centre("Star", row, 222f + i * 44f, 0f, 38f, 38f), UiKit.Star, i < stars ? UiKit.Medals[3] : UiKit.Dim);
            Button(row, "Go there", 490f, 0f, 180f, 54f, () => GoThere(s));
            y -= 80f;
        }

        void SettingsPage()
        {
            RectTransform panel = Panel("SETTINGS", 860f, 1060f);
            GameSettings s = events.Records.Settings;

            UiKit.Text(UiKit.Centre("VolumeLabel", panel, -190f, 380f, 340f, 40f), font, 28f, UiKit.White, TextAlignmentOptions.Left)
                .text = "Master volume";
            var percent = UiKit.Text(UiKit.Centre("VolumeValue", panel, 330f, 380f, 100f, 40f), font, 26f, UiKit.White);
            percent.SetText("{0}%", Mathf.RoundToInt(s.masterVolume * 100f));
            Slider(panel, 130f, 380f, 280f, Mathf.RoundToInt(s.masterVolume * 10f), value =>
            {
                Change(x => x.masterVolume = value / 10f);
                percent.SetText("{0}%", value * 10);
            });

            Toggle(panel, 300f, 1, "Motion blur", s.motionBlur ? "On" : "Off", x => x.motionBlur = !x.motionBlur);
            Toggle(panel, 220f, 2, "Camera shake", s.cameraShake ? "On" : "Off", x => x.cameraShake = !x.cameraShake);
            Toggle(panel, 140f, 3, "Full screen", s.fullScreen ? "On" : "Off", x => x.fullScreen = !x.fullScreen);
            Toggle(panel, 60f, 4, "Speed units", s.mph ? "mph" : "km/h", x => x.mph = !x.mph);
            Toggle(panel, -20f, 5, "Time of day", ((TimeOfDay)s.timeOfDay).ToString(), x => x.timeOfDay = (x.timeOfDay + 1) % 3);
            Toggle(panel, -100f, 6, "Graphics", ((GraphicsLevel)s.quality).ToString(), x => x.quality = 1 - x.quality);
            Toggle(panel, -180f, 7, "60 FPS cap", s.cap60 ? "On" : "Off", x => x.cap60 = !x.cap60);
            Button(panel, "Reset progress", 0f, -270f, 380f, 64f, () => Open(MenuPage.ConfirmReset));
            BackButton(panel);
        }

        void Toggle(RectTransform panel, float y, int index, string label, string value, Action<GameSettings> flip)
        {
            UiKit.Text(UiKit.Centre(label, panel, -190f, y, 340f, 40f), font, 28f, UiKit.White, TextAlignmentOptions.Left).text = label;
            Button(panel, value, 210f, y, 280f, 60f, () =>
            {
                Change(flip);
                Show(MenuPage.Settings, index);
            });
        }

        void ConfirmPage()
        {
            RectTransform panel = Panel("RESET PROGRESS?", 760f, 420f);
            UiKit.Text(UiKit.Centre("Text", panel, 0f, 40f, 700f, 40f), font, 26f, UiKit.White).text =
                "All best results, stars and medals are erased.";
            Button(panel, "Cancel", -170f, -100f, 300f, 64f, () => Open(MenuPage.Settings));
            Button(panel, "Erase", 170f, -100f, 300f, 64f, () =>
            {
                events.Records.ResetProgress();
                Open(MenuPage.Settings);
            });
        }

        void ControlsPage()
        {
            RectTransform panel = Panel("CONTROLS", 1100f, 900f);
            string[,] rows =
            {
                { "", "Keyboard", "Gamepad" }, { "Accelerate", "W", "Right trigger" }, { "Brake / reverse", "S", "Left trigger" },
                { "Steer", "A / D", "Left stick" }, { "Handbrake", "Space", "A" }, { "Switch camera", "C", "Right stick press" },
                { "Reset car", "R", "Y" }, { "Start a sprint", "E", "X" }, { "Restart sprint (hold: quit)", "Backspace", "View" },
                { "Pause / back", "Esc", "Menu / B" },
            };
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                float y = 280f - i * 58f;
                Color colour = i == 0 ? UiKit.Red : UiKit.White;
                for (int c = 0; c < 3; c++)
                    UiKit.Text(UiKit.Centre("Cell", panel, -250f + c * 320f - (c == 0 ? 40f : 0f), y, c == 0 ? 420f : 300f, 40f), font, 26f, colour,
                        c == 0 ? TextAlignmentOptions.Left : TextAlignmentOptions.Center).text = rows[i, c];
            }
            BackButton(panel);
        }

        void CreditsPage()
        {
            RectTransform panel = Panel("CREDITS", 1400f, 900f);
            var text = UiKit.Text(UiKit.Centre("Text", panel, 0f, -5f, 1300f, 660f), font, 23f, UiKit.White, TextAlignmentOptions.TopLeft);
            text.fontStyle = FontStyles.Normal;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.enableAutoSizing = true;
            text.fontSizeMin = 14f;
            text.fontSizeMax = 23f;
            text.text = Plain(credits != null ? credits.text : "Credits file missing: run REDLINE/Build Events.");
            BackButton(panel);
        }

        /// <summary>The Markdown of the credits file as plain text with red headings.</summary>
        static string Plain(string markdown)
        {
            var lines = new List<string>();
            foreach (string raw in markdown.Replace("\r", "").Split('\n'))
            {
                string line = raw.Replace("**", "").Replace("`", "");
                if (line.StartsWith("# ")) continue;
                if (line.StartsWith("## ")) line = "<color=#EE292E><b>" + line.Substring(3) + "</b></color>";
                else if (line.StartsWith("- ")) line = "•  " + line.Substring(2);
                if (line.Length == 0 && (lines.Count == 0 || lines[lines.Count - 1].Length == 0)) continue;
                lines.Add(line);
            }
            return string.Join("\n", lines);
        }

        // ---------------------------------------------------------------- races

        void RacesPage()
        {
            RectTransform panel = Panel("RACES", 1280f, 900f);
            RaceRouteData route = races.Routes[raceRoute];
            if (!route.allowsElimination) raceMode = RaceMode.Race;

            if (routeMaps == null) routeMaps = new Texture2D[races.Routes.Count];
            if (routeMaps[raceRoute] == null) routeMaps[raceRoute] = RouteMap(events.Map, route);
            var map = UiKit.Centre("Map", panel, 300f, -10f, 600f, 600f).gameObject.AddComponent<RawImage>();
            map.texture = routeMaps[raceRoute];
            map.raycastTarget = false;

            Choice(panel, 0, 240f, "Route", route.title, () => raceRoute = (raceRoute + 1) % races.Routes.Count);
            Choice(panel, 1, 150f, "Mode", raceMode.ToString(), () =>
            {
                if (route.allowsElimination) raceMode = raceMode == RaceMode.Race ? RaceMode.Elimination : RaceMode.Race;
            });
            Choice(panel, 2, 60f, "Difficulty", raceDifficulty.ToString(), () => raceDifficulty = (Difficulty)(((int)raceDifficulty + 1) % 3));

            bool withPolice = racePolice && raceMode == RaceMode.Race;
            if (raceMode == RaceMode.Race)
                Choice(panel, 3, -30f, "Police", racePolice ? "On" : "Off", () => racePolice = !racePolice);

            string distance = raceMode == RaceMode.Elimination ? $"last car out every {RaceManager.EliminationSeconds:F0} s"
                : route.laps > 1 ? $"{route.laps} laps of {route.lapLength / 1000f:F1} km" : $"{route.lapLength / 1000f:F1} km";
            UiKit.Text(UiKit.Centre("Distance", panel, -320f, -92f, 520f, 36f), font, 24f, UiKit.White).text = distance + "  ·  6 cars";
            SaveData.RaceRecord best = events.Records.GetRace(RaceManager.RecordId(route, raceMode, raceDifficulty, withPolice));
            UiKit.Text(UiKit.Centre("BestLabel", panel, -320f, -140f, 520f, 30f), font, 22f, UiKit.Red).text =
                withPolice ? "BEST RESULT WITH POLICE" : "BEST RESULT";
            UiKit.Text(UiKit.Centre("Best", panel, -320f, -180f, 520f, 44f), font, 34f, UiKit.White).text =
                best == null ? "-" : $"{Ordinal(best.position)}  ·  {EventManager.FormatTime(best.time)}";
            if (best != null)
                UiKit.Image(UiKit.Centre("Medal", panel, -320f, -224f, 34f, 34f), UiKit.Disc,
                    UiKit.Medals[best.position <= 3 ? 4 - best.position : 0]);

            Button(panel, "Start", -320f, -296f, 420f, 72f, () => StartRace(raceRoute, raceMode, raceDifficulty, withPolice));
            BackButton(panel);
        }

        void Choice(RectTransform panel, int index, float y, string label, string value, Action next, MenuPage page = MenuPage.Races)
        {
            UiKit.Text(UiKit.Centre(label + "Label", panel, -480f, y, 200f, 40f), font, 26f, UiKit.White, TextAlignmentOptions.Left).text = label;
            Button(panel, value, -240f, y, 320f, 64f, () =>
            {
                next();
                Show(page, index);
            });
            selectables[selectables.Count - 1].name = label;
        }

        /// <summary>The roads in grey with the route in red and its start in white, framed on the route.</summary>
        static Texture2D RouteMap(RoadMap map, RaceRouteData route)
        {
            const int size = 512;
            var bounds = new Bounds(route.centre[0], Vector3.zero);
            foreach (Vector3 p in route.centre) bounds.Encapsulate(p);
            float span = Mathf.Max(bounds.size.x, bounds.size.z) * 1.15f;
            Vector2 origin = new Vector2(bounds.center.x - span * 0.5f, bounds.center.z - span * 0.5f);
            float scale = size / span;
            var pixels = new Color32[size * size];
            var back = new Color32(14, 17, 22, 220);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = back;

            void Dot(Vector3 world, float radius, Color32 colour)
            {
                float cx = (world.x - origin.x) * scale, cy = (world.z - origin.y) * scale;
                for (int y = (int)(cy - radius); y <= cy + radius; y++)
                    for (int x = (int)(cx - radius); x <= cx + radius; x++)
                        if (x >= 0 && y >= 0 && x < size && y < size && (x - cx) * (x - cx) + (y - cy) * (y - cy) <= radius * radius)
                            pixels[y * size + x] = colour;
            }
            void Line(Vector3 a, Vector3 b, float radius, Color32 colour)
            {
                int steps = Mathf.CeilToInt(Vector3.Distance(a, b) * scale) + 1;
                for (int k = 0; k <= steps; k++) Dot(Vector3.Lerp(a, b, k / (float)steps), radius, colour);
            }

            var grey = new Color32(105, 110, 120, 255);
            foreach (RoadMap.Road road in map.roads)
                for (int i = 0; i + 1 < road.points.Length + (road.closed ? 1 : 0); i++)
                    Line(road.points[i], road.points[(i + 1) % road.points.Length], 2.5f, grey);
            var red = new Color32(238, 41, 46, 255);
            float from = route.startS, to = route.closed ? route.Length : route.startS + route.lapLength;
            for (float s = from; s < to; s += 8f) Line(route.At(s), route.At(Mathf.Min(to, s + 8f)), 5f, red);
            Dot(route.At(from), 11f, new Color32(250, 250, 250, 255));
            if (!route.closed) Dot(route.At(to), 11f, new Color32(255, 200, 40, 255));

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        static string Ordinal(int n) => n == 1 ? "1st" : n == 2 ? "2nd" : n == 3 ? "3rd" : n + "th";

        void ResultPage()
        {
            shownResults = races.ResultsVersion;
            RectTransform panel = Panel(races.Route.title.ToUpperInvariant(), 900f, 900f);
            string medal = races.Medal == 3 ? "GOLD MEDAL" : races.Medal == 2 ? "SILVER MEDAL"
                : races.Medal == 1 ? "BRONZE MEDAL" : "NO MEDAL";
            UiKit.Text(UiKit.Centre("Mode", panel, 0f, 312f, 800f, 30f), font, 22f, UiKit.Red).text =
                $"{races.Mode}  ·  {races.Difficulty}{(races.PoliceRace ? "  ·  police" : "")}".ToUpperInvariant();
            UiKit.Text(UiKit.Centre("Place", panel, 0f, 254f, 800f, 70f), font, 62f, UiKit.White).text =
                $"{Ordinal(races.PlayerPosition)} PLACE";
            UiKit.Image(UiKit.Centre("Medal", panel, -170f, 196f, 36f, 36f), UiKit.Disc, UiKit.Medals[races.Medal]);
            UiKit.Text(UiKit.Centre("MedalName", panel, 30f, 196f, 340f, 34f), font, 26f, UiKit.White, TextAlignmentOptions.Left).text =
                races.NewRecord ? medal + "  ·  NEW BEST" : medal;

            var order = races.Standings;
            for (int i = 0; i < order.Count; i++)
            {
                Racer r = order[i];
                float y = 126f - i * 58f;
                RectTransform row = UiKit.Centre("Row" + i, panel, 0f, y, 780f, 50f);
                UiKit.Image(row, UiKit.Rounded, new Color(1f, 1f, 1f, r.isPlayer ? 0.18f : 0.05f));
                UiKit.Text(UiKit.Centre("Place", row, -345f, 0f, 70f, 36f), font, 26f, UiKit.White).text = (i + 1).ToString();
                UiKit.Image(UiKit.Centre("Dot", row, -280f, 0f, 22f, 22f), UiKit.Disc, r.colour);
                UiKit.Text(UiKit.Centre("Name", row, -110f, 0f, 290f, 36f), font, 26f, UiKit.White, TextAlignmentOptions.Left).text = r.name;
                UiKit.Text(UiKit.Centre("Time", row, 210f, 0f, 320f, 36f), font, 26f, UiKit.White, TextAlignmentOptions.Right).text =
                    r.finished ? EventManager.FormatTime(r.finishTime)
                    : r.eliminated ? "out at " + EventManager.FormatTime(r.eliminatedAt) : "still racing";
            }
            Button(panel, "Retry", -170f, -360f, 300f, 66f, RestartRace);
            Button(panel, "Continue", 170f, -360f, 300f, 66f, Continue);
        }

        // ---------------------------------------------------------------- widgets

        void Button(Transform parent, string label, float x, float y, float w, float h, Action action)
        {
            RectTransform rect = UiKit.Centre(label, parent, x, y, w, h);
            var image = UiKit.Image(rect, UiKit.Rounded, Color.white);
            image.raycastTarget = true;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.colors = Colours(new Color(1f, 1f, 1f, 0.1f));
            button.onClick.AddListener(() => action());
            rect.gameObject.AddComponent<SelectOnHover>();
            UiKit.Text(UiKit.Centre("Label", rect, 0f, 0f, w, h), font, Mathf.Min(30f, h * 0.45f), UiKit.White).text = label;
            selectables.Add(button);
        }

        static ColorBlock Colours(Color normal) => new ColorBlock
        {
            normalColor = normal, highlightedColor = UiKit.Red, selectedColor = UiKit.Red,
            pressedColor = new Color(0.65f, 0.1f, 0.12f), disabledColor = normal, colorMultiplier = 1f, fadeDuration = 0f
        };

        void Slider(Transform parent, float x, float y, float w, int value, Action<int> changed)
        {
            RectTransform rect = UiKit.Centre("Slider", parent, x, y, w, 40f);
            RectTransform track = UiKit.Centre("Track", rect, 0f, 0f, w, 12f);
            UiKit.Image(track, UiKit.Rounded, UiKit.Dim).raycastTarget = true;
            RectTransform fill = UiKit.Centre("Fill", track, 0f, 0f, 0f, 0f);
            UiKit.Image(fill, null, UiKit.Red);
            RectTransform handle = UiKit.Centre("Handle", rect, 0f, 0f, 30f, 0f);
            var knob = UiKit.Image(handle, UiKit.Disc, Color.white);
            knob.raycastTarget = true;
            knob.preserveAspect = true;

            var slider = rect.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle;
            fill.offsetMin = fill.offsetMax = handle.offsetMin = handle.offsetMax = Vector2.zero;
            handle.sizeDelta = new Vector2(30f, 0f);
            slider.targetGraphic = knob;
            slider.colors = Colours(UiKit.White);
            slider.minValue = 0f;
            slider.maxValue = 10f;
            slider.wholeNumbers = true;
            slider.SetValueWithoutNotify(value);
            slider.onValueChanged.AddListener(v => changed(Mathf.RoundToInt(v)));
            rect.gameObject.AddComponent<SelectOnHover>();
            selectables.Add(slider);
        }
    }
}

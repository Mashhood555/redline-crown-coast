using System;
using System.Collections.Generic;
using Redline.Events;
using Redline.Vehicle;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Redline.UI
{
    public enum MenuPage { None, Main, Pause, Events, Settings, Controls, Credits, ConfirmReset }

    /// <summary>
    /// Main menu, pause menu and their pages, built in code in the HUD's style. While a page is open no input
    /// reaches the car; pausing stops game time and all world sound. Works with mouse, keyboard and gamepad.
    /// </summary>
    [DefaultExecutionOrder(105)]   // after VehicleCamera, which it replaces on the main menu
    public class GameMenu : MonoBehaviour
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
            // A script reload in Play Mode drops the buttons' click handlers: build the open page again.
            if (started && IsOpen) Open(Page);
        }

        void OnDisable()
        {
            pause.Disable();
            back.Disable();
        }

        void OnDestroy()
        {
            pause?.Dispose();
            back?.Dispose();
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
            if (page == MenuPage.Main || page == MenuPage.Pause) root = page;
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
            else if (Page == MenuPage.ConfirmReset) Open(MenuPage.Settings);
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

        public void GoToStart()
        {
            events.Abandon();
            car.Teleport(startPosition, startRotation);
            Close();
        }

        /// <summary>Puts the car on the road 150 m before an event, facing it.</summary>
        public void GoThere(float eventS)
        {
            events.Abandon();
            float s = eventS - GoThereRunUp;
            car.Teleport(events.Map.At(s) + Vector3.up * 0.1f, Quaternion.LookRotation(events.Map.Direction(s)));
            Close();
        }

        void ToMainMenu()
        {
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
            if (Application.isEditor) return;
            if (s.fullScreen && Screen.fullScreenMode != FullScreenMode.FullScreenWindow)
                Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
            else if (!s.fullScreen && Screen.fullScreenMode != FullScreenMode.Windowed)
                Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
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
            Stack(column, 150f, ("Drive", Close), ("Events", () => Open(MenuPage.Events)), ("Settings", () => Open(MenuPage.Settings)),
                ("Controls", () => Open(MenuPage.Controls)), ("Credits", () => Open(MenuPage.Credits)), ("Quit", Quit));
        }

        void PausePage()
        {
            RectTransform panel = Panel("PAUSED", 560f, 800f);
            Stack(panel, 250f, ("Resume", Close), ("Go to start", GoToStart), ("Events", () => Open(MenuPage.Events)),
                ("Settings", () => Open(MenuPage.Settings)), ("Controls", () => Open(MenuPage.Controls)),
                ("Main menu", ToMainMenu), ("Quit", Quit));
        }

        void Stack(Transform parent, float top, params (string label, Action action)[] buttons)
        {
            for (int i = 0; i < buttons.Length; i++)
                Button(parent, buttons[i].label, 0f, top - i * 84f, 380f, 68f, buttons[i].action);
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
            RectTransform panel = Panel("SETTINGS", 860f, 800f);
            GameSettings s = events.Records.Settings;

            UiKit.Text(UiKit.Centre("VolumeLabel", panel, -190f, 250f, 340f, 40f), font, 28f, UiKit.White, TextAlignmentOptions.Left)
                .text = "Master volume";
            var percent = UiKit.Text(UiKit.Centre("VolumeValue", panel, 330f, 250f, 100f, 40f), font, 26f, UiKit.White);
            percent.SetText("{0}%", Mathf.RoundToInt(s.masterVolume * 100f));
            Slider(panel, 130f, 250f, 280f, Mathf.RoundToInt(s.masterVolume * 10f), value =>
            {
                Change(x => x.masterVolume = value / 10f);
                percent.SetText("{0}%", value * 10);
            });

            Toggle(panel, 160f, 1, "Motion blur", s.motionBlur ? "On" : "Off", x => x.motionBlur = !x.motionBlur);
            Toggle(panel, 80f, 2, "Camera shake", s.cameraShake ? "On" : "Off", x => x.cameraShake = !x.cameraShake);
            Toggle(panel, 0f, 3, "Full screen", s.fullScreen ? "On" : "Off", x => x.fullScreen = !x.fullScreen);
            Toggle(panel, -80f, 4, "Speed units", s.mph ? "mph" : "km/h", x => x.mph = !x.mph);
            Button(panel, "Reset progress", 0f, -200f, 380f, 64f, () => Open(MenuPage.ConfirmReset));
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

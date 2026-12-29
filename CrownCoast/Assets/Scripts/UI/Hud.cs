using Redline.Events;
using Redline.Police;
using Redline.Racing;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>
    /// Builds the HUD canvas at start and updates it. Laid out for 1920x1080 and scaled to the screen; everything
    /// stays inside the safe area, with extra room at the top for the MacBook notch.
    /// </summary>
    public class Hud : MonoBehaviour
    {
        const float NotchMargin = 40f;

        [SerializeField] EventManager events;
        [SerializeField] Camera view;
        [SerializeField] TMP_FontAsset font;
        [SerializeField] UiSounds sounds;
        [SerializeField] RaceManager races;
        [SerializeField] DriftEventManager drift;
        [SerializeField] PoliceManager police;

        RectTransform safe;
        Rect appliedSafe;
        Vector2Int appliedScreen;

        public Speedometer Speedometer { get; private set; }
        public Minimap Minimap { get; private set; }
        public EventPanel Panel { get; private set; }
        public WorldMarkers Markers { get; private set; }
        public RaceHud Race { get; private set; }
        public DriftHud Drift { get; private set; }
        public ChaseHud Chase { get; private set; }
        public Canvas Canvas { get; private set; }

        bool visible = true;
        /// <summary>Off while a menu is open.</summary>
        public bool Visible
        {
            get => visible;
            set
            {
                visible = value;
                if (Canvas != null) Canvas.enabled = value;
            }
        }

        void Start() => Build();

        void Build()
        {
            Transform old = transform.Find("HudCanvas");
            if (old != null) Destroy(old.gameObject);
            var root = new GameObject("HudCanvas", typeof(Canvas), typeof(CanvasScaler));
            root.transform.SetParent(transform, false);
            Canvas = root.GetComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.enabled = visible;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var full = UiKit.Centre("Markers", root.transform, 0f, 0f, 0f, 0f);
            full.anchorMin = Vector2.zero;
            full.anchorMax = Vector2.one;
            safe = UiKit.Centre("Safe", root.transform, 0f, 0f, 0f, 0f);

            Markers = new WorldMarkers(full, font, events, races);
            Speedometer = new Speedometer(safe, font, events.Car, events.Input);
            Minimap = new Minimap(safe, font, events, races, police);
            Panel = new EventPanel(safe, font, events);
            if (races != null) Race = new RaceHud(full, safe, font, races);
            if (drift != null) Drift = new DriftHud(safe, font, drift);
            if (police != null) Chase = new ChaseHud(safe, font, police);
            ApplySafeArea();

            events.Finished += Panel.Show;
            events.Sounded += sounds.Play;
        }

        void OnDestroy()
        {
            if (events == null || Panel == null) return;
            events.Finished -= Panel.Show;
            events.Sounded -= sounds.Play;
        }

        void ApplySafeArea()
        {
            appliedSafe = Screen.safeArea;
            appliedScreen = new Vector2Int(Screen.width, Screen.height);
            safe.anchorMin = new Vector2(appliedSafe.xMin / Screen.width, appliedSafe.yMin / Screen.height);
            safe.anchorMax = new Vector2(appliedSafe.xMax / Screen.width, appliedSafe.yMax / Screen.height);
            safe.offsetMin = Vector2.zero;
            safe.offsetMax = new Vector2(0f, -NotchMargin);
        }

        void LateUpdate()
        {
            if (Speedometer == null) Build();   // a script reload in Play Mode loses the built HUD
            if (appliedSafe != Screen.safeArea || appliedScreen.x != Screen.width || appliedScreen.y != Screen.height)
                ApplySafeArea();
            Speedometer.Tick();
            Minimap.Tick(events.Car.transform);
            Panel.Tick(Time.deltaTime);
            Markers.Tick(view, events.Car.transform.position, Panel.Covered);
            Race?.Tick(view, Time.deltaTime);
            Drift?.Tick(Time.deltaTime);
            Chase?.Tick(Time.deltaTime);
        }
    }
}

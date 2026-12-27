using Redline.Events;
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

        RectTransform safe;
        Rect appliedSafe;
        Vector2Int appliedScreen;

        public Speedometer Speedometer { get; private set; }
        public Minimap Minimap { get; private set; }
        public EventPanel Panel { get; private set; }
        public WorldMarkers Markers { get; private set; }
        public Canvas Canvas { get; private set; }

        void Start()
        {
            var root = new GameObject("HudCanvas", typeof(Canvas), typeof(CanvasScaler));
            root.transform.SetParent(transform, false);
            Canvas = root.GetComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var full = UiKit.Centre("Markers", root.transform, 0f, 0f, 0f, 0f);
            full.anchorMin = Vector2.zero;
            full.anchorMax = Vector2.one;
            safe = UiKit.Centre("Safe", root.transform, 0f, 0f, 0f, 0f);

            Markers = new WorldMarkers(full, font, events);
            Speedometer = new Speedometer(safe, font, events.Car, events.Input);
            Minimap = new Minimap(safe, font, events);
            Panel = new EventPanel(safe, font, events);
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
            if (appliedSafe != Screen.safeArea || appliedScreen.x != Screen.width || appliedScreen.y != Screen.height)
                ApplySafeArea();
            Speedometer.Tick();
            Minimap.Tick(events.Car.transform);
            Panel.Tick(Time.deltaTime);
            Markers.Tick(view, events.Car.transform.position);
        }
    }
}

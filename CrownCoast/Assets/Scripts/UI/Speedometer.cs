using Redline.Events;
using Redline.Vehicle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>Bottom right: speed, rev arc, gear, ABS and handbrake lights.</summary>
    public class Speedometer
    {
        const float Sweep = 0.75f;          // of a full circle, open at the bottom
        const float RedFrom = 0.9f;         // of the limiter

        readonly VehicleController car;
        readonly VehicleInput input;
        readonly Image revs, abs, handbrake;
        readonly TextMeshProUGUI speed, gear, unit;
        bool shownMph;
        int shownSpeed = -1, shownGear = int.MinValue;

        /// <summary>The number on screen, for the tests.</summary>
        public int ShownSpeed => shownSpeed;
        public int ShownGear => shownGear;
        public float ShownRevs => revs.fillAmount / Sweep;

        public Speedometer(Transform parent, TMP_FontAsset font, VehicleController car, VehicleInput input)
        {
            this.car = car;
            this.input = input;
            RectTransform root = UiKit.Rect("Speedometer", parent, new Vector2(1f, 0f), new Vector2(-40f, 36f), new Vector2(320f, 320f));
            UiKit.Image(UiKit.Centre("Back", root, 0f, 0f, 320f, 320f), UiKit.Disc, UiKit.Panel);

            Arc(root, "Track", UiKit.Dim).fillAmount = Sweep;
            Image limit = Arc(root, "Limit", new Color(0.93f, 0.16f, 0.18f, 0.45f));
            limit.fillAmount = Sweep * (1f - RedFrom);
            // Same start as the other arcs, turned on clockwise to where the red zone begins.
            limit.rectTransform.localEulerAngles = new Vector3(0f, 0f, -45f - 360f * Sweep * RedFrom);
            revs = Arc(root, "Revs", UiKit.White);

            speed = UiKit.Text(UiKit.Centre("Speed", root, 0f, 28f, 260f, 110f), font, 96f, UiKit.White);
            unit = UiKit.Text(UiKit.Centre("Unit", root, 0f, -32f, 120f, 30f), font, 22f, UiKit.White);
            unit.text = "km/h";
            gear = UiKit.Text(UiKit.Centre("Gear", root, 0f, -88f, 100f, 62f), font, 52f, UiKit.Red);
            // Inside the ring: its inner edge is 126 units from the centre.
            abs = Light(root, font, "ABS", -52f, new Color(1f, 0.72f, 0.1f));
            handbrake = Light(root, font, "P", 52f, UiKit.Red);
        }

        static Image Arc(Transform root, string name, Color colour)
        {
            Image image = UiKit.Image(UiKit.Centre(name, root, 0f, 0f, 300f, 300f), UiKit.Ring, colour);
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Radial360;
            image.fillOrigin = (int)Image.Origin360.Bottom;
            image.fillClockwise = true;
            // Turned so that the arc starts at the lower left.
            image.rectTransform.localEulerAngles = new Vector3(0f, 0f, -45f);
            return image;
        }

        static Image Light(Transform root, TMP_FontAsset font, string label, float x, Color colour)
        {
            Image image = UiKit.Image(UiKit.Centre(label, root, x, -84f, 44f, 26f), UiKit.Rounded, colour);
            UiKit.Text(UiKit.Centre("Label", image.transform, 0f, 0f, 44f, 26f), font, 16f, Color.black).text = label;
            return image;
        }

        public void Tick()
        {
            if (shownMph != Units.Mph)
            {
                shownMph = Units.Mph;
                unit.text = Units.SpeedUnit;
                shownSpeed = -1;
            }
            int now = Mathf.RoundToInt(Units.Convert(car.SpeedKmh));
            if (now != shownSpeed) speed.SetText("{0}", shownSpeed = now);
            if (car.Gear != shownGear)
            {
                shownGear = car.Gear;
                if (shownGear < 0) gear.SetText("R");
                else gear.SetText("{0}", shownGear);
            }
            float rev = Mathf.Clamp01(car.Rpm / car.Config.limiterRpm);
            revs.fillAmount = Sweep * rev;
            revs.color = rev >= RedFrom ? UiKit.Red : UiKit.White;
            Set(abs, car.IsAbsActive);
            Set(handbrake, input.Handbrake);
        }

        static void Set(Image light, bool on)
        {
            float alpha = on ? 1f : 0.16f;
            if (light.color.a == alpha) return;
            Color c = light.color;
            c.a = alpha;
            light.color = c;
        }
    }
}

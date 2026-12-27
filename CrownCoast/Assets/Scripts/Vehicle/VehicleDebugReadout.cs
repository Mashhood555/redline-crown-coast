using System.Text;
using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>Small developer readout (speed, gear, RPM, drift angle, FPS). F1 toggles it.</summary>
    public class VehicleDebugReadout : MonoBehaviour
    {
        [SerializeField] VehicleController vehicle;
        [SerializeField] VehicleInput input;
        bool visible;   // off until F1; the HUD shows what a player needs

        readonly StringBuilder sb = new StringBuilder(128);
        string text = "";
        GUIStyle style;
        float smoothedDt = 0.016f;
        float nextRefresh;

        void Update()
        {
            if (input.DebugTogglePressed) visible = !visible;

            smoothedDt = Mathf.Lerp(smoothedDt, Time.unscaledDeltaTime, 0.05f);
            if (!visible || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;   // rebuild the string at 10 Hz to avoid per-frame allocations

            int gear = vehicle.Gear;
            sb.Clear();
            sb.Append(vehicle.SpeedKmh.ToString("0")).Append(" km/h\n");
            sb.Append("Gear ").Append(gear < 0 ? "R" : gear.ToString()).Append('\n');
            sb.Append(vehicle.Rpm.ToString("0")).Append(" rpm\n");
            sb.Append("Drift ").Append(vehicle.DriftAngle.ToString("0")).Append("°\n");
            sb.Append((1f / smoothedDt).ToString("0")).Append(" FPS");
            if (vehicle.IsAbsActive) sb.Append("\nABS");
            text = sb.ToString();
        }

        void OnGUI()
        {
            if (!visible) return;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
                style.normal.textColor = Color.white;
            }
            GUI.Label(new Rect(16f, 12f, 260f, 170f), text, style);
        }
    }
}

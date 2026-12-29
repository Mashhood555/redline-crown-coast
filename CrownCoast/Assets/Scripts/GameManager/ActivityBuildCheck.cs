#if DEBUG || UNITY_EDITOR
using System.Collections;
using System.IO;
using Redline.Events;
using Redline.Police;
using Redline.UI;
using Redline.Vehicle;
using UnityEngine;

namespace Redline.Dev
{
    /// <summary>
    /// The third build check (-redlinePhase activities): a short police chase and a drift run, with screenshots,
    /// a count of black and white blobs and the frame rate.
    /// </summary>
    public partial class BuildCheck
    {
        IEnumerator Activities()
        {
            PoliceManager police = null;
            DriftEventManager drift = null;
            foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (police == null) police = root.GetComponentInChildren<PoliceManager>();
                if (drift == null) drift = root.GetComponentInChildren<DriftEventManager>();
            }
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            // The car goes to its place first, so that the police start behind it there.
            var city = drift.Events[0].route;
            car.Teleport(city.At(60f) + Vector3.up * 0.1f, Quaternion.LookRotation(city.Direction(60f)));
            yield return Wait(1f);
            menu.StartChase();
            police.SkipToHeat(3);
            yield return Measured("chase", city, 18f, 16f, false, () => police.State == ChaseState.Chasing && police.Out >= 4,
                () => $"police out {police.Out}, heat {police.Heat}, state {police.State}, {F(police.ChaseTime, 1)} s");
            menu.Open(MenuPage.Pause);
            police.QuitChase();
            menu.Drive();

            menu.StartDrift(1, DriftKind.Battle, Redline.Racing.Difficulty.Normal);
            var descent = drift.Events[1].route;
            yield return Wait(3.5f);
            yield return Measured("drift", descent, 20f, 40f, true, () => drift.Total > 200f && drift.Scorer.Current > 40f,
                () => $"state {drift.State}, {F(drift.Total, 0)} pts, progress {F(drift.Progress, 0)} m");
            drift.Quit();
        }

        /// <summary>Follows the route, slowing for bends; with drifting on, it flicks the car into them with the handbrake.</summary>
        IEnumerator DriveFor(Redline.Racing.RaceRouteData route, float speed, float seconds, bool drifting, System.Action each)
        {
            VehicleInput input = events.Input;
            var step = new WaitForFixedUpdate();
            float flick = 0f, cooldown = 0f, side = 0f;
            float s = route.NearestAnywhere(car.Body.position, out _);
            for (float until = Time.time + seconds; Time.time < until;)
            {
                s = route.Nearest(car.Body.position, s, 24f, out float lateral);
                bool safe = Mathf.Abs(lateral) < route.HalfWidthAt(s) - 1f;
                float ahead = Vector3.SignedAngle(route.Direction(s + 4f), route.Direction(s + 30f), Vector3.up);
                cooldown -= Time.fixedDeltaTime;
                if (drifting && flick <= 0f && cooldown <= 0f && safe && !car.IsHoldingDrift && Mathf.Abs(ahead) > 15f && car.SpeedKmh > 40f)
                {
                    flick = 0.45f;
                    side = Mathf.Sign(ahead);
                    cooldown = 2.5f;
                }
                float look = Mathf.Clamp(5f + 0.35f * car.Speed, 8f, 32f);
                Vector3 local = car.transform.InverseTransformPoint(route.At(s + look));
                float steer = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * 3f, -1f, 1f);
                float target = speed;
                for (float d = 0f; d < 60f; d += 10f)
                {
                    float turn = Vector3.Angle(route.Direction(s + d), route.Direction(s + d + 12f)) * Mathf.Deg2Rad;
                    if (turn > 0.03f) target = Mathf.Min(target, Mathf.Sqrt(8f * 12f / turn + 14f * d));
                }
                if (flick > 0f)
                {
                    flick -= Time.fixedDeltaTime;
                    input.SetOverride(1f, 0f, side, true);
                }
                else if (car.IsHoldingDrift && safe)
                    input.SetOverride(car.ForwardSpeed < speed ? 0.85f : 0.35f, 0f, steer, false);
                else
                {
                    float over = car.ForwardSpeed - target;
                    input.SetOverride(over > 0f ? 0f : 0.7f, over > 1f ? Mathf.Clamp01((over - 1f) * 0.25f) : 0f, steer, false);
                }
                yield return step;
                each?.Invoke();
            }
        }

        IEnumerator Measured(string name, Redline.Racing.RaceRouteData route, float speed, float seconds, bool drifting,
            System.Func<bool> picture, System.Func<string> state)
        {
            int first = Time.frameCount;
            float start = Time.realtimeSinceStartup, atShot = 0f;
            bool focused = true, shot = false;
            string seen = "";
            Texture2D image = null;
            IEnumerator Capture()
            {
                yield return new WaitForEndOfFrame();
                image = ScreenCapture.CaptureScreenshotAsTexture();
            }
            yield return DriveFor(route, speed, seconds, drifting, () =>
            {
                focused &= Application.isFocused;
                atShot += Time.fixedDeltaTime;
                if (shot || atShot < 6f || !picture()) return;
                shot = true;
                seen = state();
                StartCoroutine(Capture());
            });
            float fps = (Time.frameCount - first) / (Time.realtimeSinceStartup - start);
            if (!shot) { seen = "picture condition never met; " + state(); yield return Capture(); }
            File.WriteAllBytes(Path.Combine(outDir, $"build_{name}.png"), image.EncodeToPNG());
            Color32[] pixels = image.GetPixels32();
            BuildShots.Count(pixels, image.width, c => c.r >= 250 && c.g >= 250 && c.b >= 250, out int white, out int whiteArea);
            BuildShots.Count(pixels, image.width, c => c.r <= 2 && c.g <= 2 && c.b <= 2, out int black, out int blackArea);
            Line($"{name}: {F(fps, 0)} fps, {image.width}x{image.height}, focused {focused}, white blobs {white} ({whiteArea} px), " +
                 $"black blobs {black} ({blackArea} px); at the picture: {seen}; at the end: {state()}");
            Destroy(image);
        }
    }
}
#endif

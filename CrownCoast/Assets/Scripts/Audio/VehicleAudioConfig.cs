using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>All volumes, curves and timings of the vehicle audio. The clips sit on the AudioSources.</summary>
    [CreateAssetMenu(menuName = "REDLINE/Vehicle Audio Config", fileName = "VehicleAudioConfig")]
    public class VehicleAudioConfig : ScriptableObject
    {
        [Header("Mix (the clips are played at these linear gains)")]
        [Range(0f, 1f)] public float masterVolume = 0.9f;
        [Range(0f, 1f)] public float engineVolume = 0.8f;
        [Range(0f, 1f)] public float squealVolume = 0.5f;
        [Range(0f, 1f)] public float windVolume = 0.6f;
        [Range(0f, 1f)] public float roadVolume = 0.3f;
        [Range(0f, 1f)] public float grassVolume = 0.35f;
        [Range(0f, 1f)] public float shiftVolume = 0.12f;
        [Range(0f, 1f)] public float popVolume = 0.2f;

        [Header("Engine")]
        [Tooltip("RPM each loop was recorded at, ascending. One on-throttle and one off-throttle loop each.")]
        public float[] layerRpms = { 1000f, 1900f, 3000f, 4300f, 5700f, 7000f, 8400f };
        [Tooltip("Time constant of the RPM smoothing (s).")]
        public float rpmSmoothTime = 0.035f;
        [Tooltip("Time constant of the on/off-throttle blend (s).")]
        public float throttleSmoothTime = 0.08f;

        [Header("Gear shift")]
        [Tooltip("Length of the throttle cut heard on an upshift (s).")]
        public float shiftCutTime = 0.12f;
        [Range(0f, 1f)] public float shiftCutVolume = 0.7f;
        [Range(0f, 1f)] public float shiftPopChance = 0.4f;

        [Header("Lift-off exhaust pops")]
        public float popMinRpm = 5500f;
        public float popWindow = 1.5f;
        public int popMin = 2;
        public int popMax = 6;
        public Vector2 popVolumeRange = new Vector2(0.45f, 1f);
        public Vector2 popPitchRange = new Vector2(0.85f, 1.2f);

        [Header("Rev limiter")]
        [Tooltip("The flutter starts this close to the limiter RPM.")]
        public float limiterMargin = 120f;
        public float limiterFlutterHz = 16f;
        [Range(0f, 1f)] public float limiterFlutterDepth = 0.45f;

        [Header("Tyre squeal (input: the tyre mark intensity, 0..1, asphalt only)")]
        public AnimationCurve squealByIntensity = new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(0.1f, 0.35f), new Keyframe(0.5f, 0.8f), new Keyframe(1f, 1f));
        public Vector2 squealPitchRange = new Vector2(0.92f, 1.08f);
        public float squealAttackTime = 0.05f;
        public float squealReleaseTime = 0.12f;

        [Header("Wind and road (X = km/h, Y = 0..1)")]
        [Tooltip("Speed at which the wind reaches full volume; it rises with speed squared.")]
        public float windFullKmh = 300f;
        public Vector2 windPitchRange = new Vector2(0.9f, 1.15f);
        public AnimationCurve roadByKmh = new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(40f, 0.35f), new Keyframe(120f, 0.75f), new Keyframe(300f, 1f));
        public AnimationCurve grassByKmh = new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(20f, 0.45f), new Keyframe(80f, 0.85f), new Keyframe(150f, 1f));

        [Header("Cockpit view (multipliers on the chase mix)")]
        [Range(0.5f, 1.5f)] public float cockpitEngine = 1.1f;
        [Range(0f, 1f)] public float cockpitWind = 0.45f;
        [Range(0f, 1f)] public float cockpitTyres = 0.6f;
        [Tooltip("Engine and exhaust low-pass cutoff inside the car (Hz).")]
        public float cockpitCutoff = 3800f;
        public float cameraBlendTime = 0.15f;
    }
}

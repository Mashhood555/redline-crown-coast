using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Redline.World
{
    public enum TimeOfDay { Day, Sunset, Night }
    public enum GraphicsLevel { Medium, High }

    /// <summary>
    /// Owns everything that changes with the time of day and the graphics level: sky, sun, haze,
    /// colour volume, reflections, street lamps, headlights and road wetness. Visual only.
    /// </summary>
    public class Atmosphere : MonoBehaviour
    {
        [Serializable]
        public class Look
        {
            public Material sky;
            public Vector3 sunEuler;
            public Color sunColor = Color.white;
            public float sunIntensity = 1f;
            public Color fogColor = Color.grey;
            public float fogDensity = 0.0003f;
            public Color ambientSky = Color.grey;
            public Color ambientHorizon = Color.grey;
            public Color ambientGround = Color.grey;
            public float reflectionIntensity = 1f;
            public VolumeProfile profile;
            [Range(0f, 1f)] public float wetness;
            public bool lamps;
            public bool headlights;
        }

        static readonly int WetnessId = Shader.PropertyToID("_RL_Wetness");
        static readonly int NightId = Shader.PropertyToID("_RL_Night");
        static readonly int WindId = Shader.PropertyToID("_RL_Wind");

        [SerializeField] Look[] looks = new Look[3];
        [SerializeField] TimeOfDay time = TimeOfDay.Day;
        [SerializeField] GraphicsLevel level = GraphicsLevel.Medium;

        [Header("Scene")]
        [SerializeField] Light sun;
        [SerializeField] Volume timeVolume;
        [SerializeField] Volume mediumVolume;
        [SerializeField] ReflectionProbe[] probes;
        [SerializeField] GameObject headlights;

        [Header("Shadows")]
        [SerializeField] float mediumShadowDistance = 110f;
        [SerializeField] float highShadowDistance = 150f;

        [Header("Street lamps")]
        [SerializeField] Vector3[] lampHeads;
        [SerializeField] Light[] lampPool;
        [SerializeField] float lampIntensity = 90f;
        [SerializeField] float lampFadeStart = 90f;
        [SerializeField] float lampFadeEnd = 130f;

        [Header("Wind: xz direction, sway in metres, speed")]
        [SerializeField] Vector4 wind = new Vector4(0.8f, 0.6f, 0.12f, 1.6f);

        int[] nearest;
        float[] nearestDistance;
        float nextLampUpdate;
        int probeFramesLeft;

        public TimeOfDay Time => time;
        public GraphicsLevel Level => level;

        void OnEnable()
        {
            nearest = new int[lampPool != null ? lampPool.Length : 0];
            nearestDistance = new float[nearest.Length];
            Apply(time);
            SetLevel(level);
        }

        public void Apply(TimeOfDay value)
        {
            time = value;
            var look = looks[(int)value];
            RenderSettings.skybox = look.sky;
            RenderSettings.sun = sun;
            sun.transform.rotation = Quaternion.Euler(look.sunEuler);
            sun.color = look.sunColor;
            sun.intensity = look.sunIntensity;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = look.fogColor;
            RenderSettings.fogDensity = look.fogDensity;
            // Set by hand: the HDRI alone leaves faces turned from the sun nearly black.
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = look.ambientSky;
            RenderSettings.ambientEquatorColor = look.ambientHorizon;
            RenderSettings.ambientGroundColor = look.ambientGround;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = look.reflectionIntensity;
            timeVolume.sharedProfile = look.profile;

            Shader.SetGlobalFloat(WetnessId, look.wetness);
            Shader.SetGlobalFloat(NightId, look.lamps ? 1f : 0f);
            Shader.SetGlobalVector(WindId, wind);

            if (headlights != null) headlights.SetActive(look.headlights);
            if (lampPool != null)
                foreach (var lamp in lampPool) lamp.enabled = false;
            nextLampUpdate = 0f;

            DynamicGI.UpdateEnvironment();
            probeFramesLeft = 3;     // render the probes after the new sky and lights have been drawn once
        }

        public void SetLevel(GraphicsLevel value)
        {
            level = value;
            if (mediumVolume != null) mediumVolume.enabled = value == GraphicsLevel.Medium;
            // Renderer 0 has screen space reflections and Surface Cache GI; renderer 1 has neither.
            var camera = Camera.main;
            if (camera != null) camera.GetUniversalAdditionalCameraData().SetRenderer(value == GraphicsLevel.Medium ? 1 : 0);
            var pipeline = UniversalRenderPipeline.asset;
            if (pipeline == null) return;
            pipeline.shadowDistance = value == GraphicsLevel.Medium ? mediumShadowDistance : highShadowDistance;
            pipeline.shadowCascadeCount = value == GraphicsLevel.Medium ? 3 : 4;
        }

        // The pipeline asset is shared with the Editor: leave it as High.
        void OnDisable()
        {
            var pipeline = UniversalRenderPipeline.asset;
            if (pipeline == null) return;
            pipeline.shadowDistance = highShadowDistance;
            pipeline.shadowCascadeCount = 4;
        }

        void Update()
        {
            if (probeFramesLeft > 0 && --probeFramesLeft == 0)
                foreach (var probe in probes) probe.RenderProbe();

            if (looks[(int)time].lamps && UnityEngine.Time.unscaledTime >= nextLampUpdate)
            {
                nextLampUpdate = UnityEngine.Time.unscaledTime + 0.2f;
                PlaceLamps();
            }
        }

        // Only a few real lights exist; they move to the lamp posts nearest the camera.
        void PlaceLamps()
        {
            var camera = Camera.main;
            int count = nearest.Length;
            if (camera == null || count == 0) return;
            // Favour lamps ahead of the camera over lamps behind it.
            Vector3 focus = camera.transform.position + camera.transform.forward * 40f;

            for (int i = 0; i < count; i++) { nearest[i] = -1; nearestDistance[i] = float.MaxValue; }
            for (int lamp = 0; lamp < lampHeads.Length; lamp++)
            {
                float distance = (lampHeads[lamp] - focus).sqrMagnitude;
                if (distance >= nearestDistance[count - 1]) continue;
                int slot = count - 1;
                while (slot > 0 && distance < nearestDistance[slot - 1])
                {
                    nearest[slot] = nearest[slot - 1];
                    nearestDistance[slot] = nearestDistance[slot - 1];
                    slot--;
                }
                nearest[slot] = lamp;
                nearestDistance[slot] = distance;
            }

            for (int i = 0; i < count; i++)
            {
                var light = lampPool[i];
                float fade = nearest[i] < 0 ? 0f : Mathf.InverseLerp(lampFadeEnd, lampFadeStart, Mathf.Sqrt(nearestDistance[i]));
                light.enabled = fade > 0f;
                if (!light.enabled) continue;
                light.transform.position = lampHeads[nearest[i]];
                light.intensity = lampIntensity * fade;
            }
        }
    }
}

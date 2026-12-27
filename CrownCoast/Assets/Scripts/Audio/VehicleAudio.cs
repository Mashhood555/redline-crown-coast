using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>
    /// Presentation only: drives the looping AudioSources (built by VehicleRigSetup) from the car's telemetry.
    /// Nothing is allocated after Awake.
    /// </summary>
    [DefaultExecutionOrder(110)]   // after the camera has handled a view switch
    public class VehicleAudio : MonoBehaviour
    {
        [SerializeField] VehicleAudioConfig config;
        [SerializeField] VehicleController vehicle;
        [SerializeField] SkidmarkRenderer skidmarks;
        [SerializeField] VehicleCamera vehicleCamera;

        [Header("Engine loops, same order as config.layerRpms")]
        [SerializeField] AudioSource[] engineOn;
        [SerializeField] AudioSource[] engineOff;

        [Header("Loops")]
        [SerializeField] AudioSource squeal;
        [SerializeField] AudioSource wind;
        [SerializeField] AudioSource road;
        [SerializeField] AudioSource grass;

        [Header("One-shots")]
        [SerializeField] AudioSource shift;
        [SerializeField] AudioSource[] popSources;
        [SerializeField] AudioClip[] popClips;

        [Tooltip("Low-pass filters of the engine and exhaust sources (cockpit view).")]
        [SerializeField] AudioLowPassFilter[] muffle;

        const float OpenCutoff = 22000f;
        const float MinPopGap = 0.09f;   // keeps a pop source from being restarted while it still sounds

        float rpm, throttle, cockpit, squealLevel, shiftCut, flutterPhase;
        int lastGear = 1, nextPopSource;
        bool popsArmed;
        readonly float[] popTimes = new float[8];
        int popCount, popIndex;
        float popClock;

#if UNITY_EDITOR
        /// <summary>Test hook: holds the engine sound at this RPM. 0 = follow the car.</summary>
        public float TestRpm { get; set; }
#endif
        public float SmoothedRpm => rpm;
        public int LayerCount => engineOn.Length;
        public float LayerRpm(int i) => config.layerRpms[i];
        public AudioSource EngineOnSource(int i) => engineOn[i];
        public AudioSource EngineOffSource(int i) => engineOff[i];
        public AudioSource Squeal => squeal;
        public AudioSource Wind => wind;
        public AudioSource Road => road;
        public AudioSource Grass => grass;
        public AudioLowPassFilter[] Muffle => muffle;
        public int ShiftsPlayed { get; private set; }
        public int PopsPlayed { get; private set; }

        void Start()
        {
            rpm = vehicle.Rpm;
            // One shared start time keeps the on and off loops of each layer in phase.
            double start = AudioSettings.dspTime + 0.1;
            for (int i = 0; i < engineOn.Length; i++)
            {
                StartLoop(engineOn[i], start);
                StartLoop(engineOff[i], start);
            }
            StartLoop(squeal, start);
            StartLoop(wind, start);
            StartLoop(road, start);
            StartLoop(grass, start);
        }

        static void StartLoop(AudioSource source, double time)
        {
            source.volume = 0f;
            source.PlayScheduled(time);
        }

        /// <summary>Exponential smoothing factor for a time constant.</summary>
        static float Follow(float dt, float time) => 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, time));

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            float targetRpm = vehicle.Rpm;
#if UNITY_EDITOR
            if (TestRpm > 0f) targetRpm = TestRpm;
#endif
            rpm = Mathf.Lerp(rpm, targetRpm, Follow(dt, config.rpmSmoothTime));

            float pedal = vehicle.DriveInput;
            UpdateGearShift(dt);
            UpdateLiftOff(dt, pedal);
            throttle = Mathf.Lerp(throttle, shiftCut > 0f ? 0f : pedal,
                                  Follow(dt, shiftCut > 0f ? 0.02f : config.throttleSmoothTime));

            bool inCockpit = vehicleCamera != null && vehicleCamera.CurrentView == VehicleCamera.View.Cockpit;
            cockpit = Mathf.MoveTowards(cockpit, inCockpit ? 1f : 0f, dt / Mathf.Max(0.01f, config.cameraBlendTime));

            UpdateEngine(dt, pedal);
            UpdateTyresAndWind(dt);
            UpdateMuffle();
        }

        void UpdateEngine(float dt, float pedal)
        {
            float[] layers = config.layerRpms;
            int last = engineOn.Length - 1;
            int low = 0;
            while (low < last - 1 && rpm >= layers[low + 1]) low++;
            float t = Mathf.InverseLerp(layers[low], layers[low + 1], rpm);

            float gain = config.masterVolume * config.engineVolume * Mathf.Lerp(1f, config.cockpitEngine, cockpit);
            if (shiftCut > 0f) gain *= config.shiftCutVolume;
            if (pedal > 0.5f && vehicle.Rpm >= vehicle.Config.limiterRpm - config.limiterMargin)
            {
                flutterPhase = Mathf.Repeat(flutterPhase + dt * config.limiterFlutterHz, 1f);
                gain *= 1f - config.limiterFlutterDepth * (0.5f - 0.5f * Mathf.Cos(flutterPhase * 2f * Mathf.PI));
            }
            else flutterPhase = 0f;

            // Equal-power crossfades: between the two nearest layers, and between on and off throttle.
            float onGain = Mathf.Sin(throttle * Mathf.PI * 0.5f), offGain = Mathf.Cos(throttle * Mathf.PI * 0.5f);
            for (int i = 0; i <= last; i++)
            {
                float weight = 0f;
                if (i == low) weight = Mathf.Cos(t * Mathf.PI * 0.5f);
                else if (i == low + 1) weight = Mathf.Sin(t * Mathf.PI * 0.5f);
                if (weight < 0.001f) weight = 0f;

                float pitch = rpm / layers[i];
                engineOn[i].pitch = pitch;
                engineOff[i].pitch = pitch;
                engineOn[i].volume = weight * onGain * gain;
                engineOff[i].volume = weight * offGain * gain;
            }
        }

        void UpdateTyresAndWind(float dt)
        {
            float slip = 0f;
            for (int i = 0; i < 4; i++)
                slip = Mathf.Max(slip, skidmarks.WheelIntensity(i) * (1f - vehicle.WheelGrass(i)));

            float target = slip > 0f ? config.squealByIntensity.Evaluate(slip) : 0f;
            squealLevel = Mathf.Lerp(squealLevel, target,
                                     Follow(dt, target > squealLevel ? config.squealAttackTime : config.squealReleaseTime));
            if (target <= 0f && squealLevel < 0.002f) squealLevel = 0f;

            float master = config.masterVolume;
            float tyres = master * Mathf.Lerp(1f, config.cockpitTyres, cockpit);
            squeal.volume = squealLevel * config.squealVolume * tyres;
            squeal.pitch = Mathf.Lerp(config.squealPitchRange.x, config.squealPitchRange.y, slip > 0f ? slip : squealLevel);

            float kmh = vehicle.SpeedKmh;
            float speed = Mathf.Clamp01(kmh / config.windFullKmh);
            wind.volume = speed * speed * config.windVolume * master * Mathf.Lerp(1f, config.cockpitWind, cockpit);
            wind.pitch = Mathf.Lerp(config.windPitchRange.x, config.windPitchRange.y, speed);

            float onRoad = 0f, onGrass = 0f;
            for (int i = 0; i < 4; i++)
            {
                if (!vehicle.WheelGrounded(i)) continue;
                onGrass += 0.25f * vehicle.WheelGrass(i);
                onRoad += 0.25f * (1f - vehicle.WheelGrass(i));
            }
            road.volume = onRoad * config.roadByKmh.Evaluate(kmh) * config.roadVolume * tyres;
            road.pitch = Mathf.Lerp(0.8f, 1.2f, speed);
            grass.volume = onGrass * config.grassByKmh.Evaluate(kmh) * config.grassVolume * tyres;
            grass.pitch = Mathf.Lerp(0.85f, 1.15f, speed);
        }

        void UpdateMuffle()
        {
            // Blend the cutoff on a log scale; the filter is off completely in the chase view.
            float cutoff = OpenCutoff * Mathf.Pow(config.cockpitCutoff / OpenCutoff, cockpit);
            bool on = cockpit > 0f;
            for (int i = 0; i < muffle.Length; i++)
            {
                muffle[i].cutoffFrequency = cutoff;
                if (muffle[i].enabled != on) muffle[i].enabled = on;
            }
        }

        void UpdateGearShift(float dt)
        {
            shiftCut = Mathf.Max(0f, shiftCut - dt);
            int gear = vehicle.Gear;
            if (lastGear > 0 && gear > lastGear)
            {
                shiftCut = config.shiftCutTime;
                shift.volume = config.shiftVolume * config.masterVolume;
                shift.pitch = Random.Range(0.95f, 1.05f);
                shift.Play();
                ShiftsPlayed++;
                if (Random.value < config.shiftPopChance) PlayPop(0.6f);
            }
            lastGear = gear;
        }

        /// <summary>Schedules a handful of irregular pops when the throttle is lifted at high revs.</summary>
        void UpdateLiftOff(float dt, float pedal)
        {
            if (pedal > 0.6f)
            {
                popsArmed = true;
                popCount = 0;   // back on the throttle: no more pops
            }
            else if (pedal < 0.15f && popsArmed)
            {
                popsArmed = false;
                if (vehicle.Gear > 0 && vehicle.Rpm > config.popMinRpm) SchedulePops();
            }

            if (popIndex >= popCount) return;
            popClock += dt;
            if (popClock < popTimes[popIndex]) return;
            PlayPop(1f);
            popIndex++;
        }

        void SchedulePops()
        {
            popCount = Mathf.Min(popTimes.Length, Random.Range(config.popMin, config.popMax + 1));
            popIndex = 0;
            popClock = 0f;
            // Random gaps of very different lengths, scaled to fit inside the window.
            float total = 0f;
            for (int i = 0; i < popCount; i++)
            {
                total += Random.Range(0.3f, 1.7f);
                popTimes[i] = total;
            }
            float scale = config.popWindow * Random.Range(0.75f, 1f) / total;
            float previous = -MinPopGap;
            for (int i = 0; i < popCount; i++)
            {
                popTimes[i] = Mathf.Max(popTimes[i] * scale, previous + MinPopGap);
                previous = popTimes[i];
            }
        }

        void PlayPop(float level)
        {
            AudioSource source = popSources[nextPopSource];
            nextPopSource = (nextPopSource + 1) % popSources.Length;
            source.clip = popClips[Random.Range(0, popClips.Length)];
            source.volume = level * config.popVolume * config.masterVolume
                            * Random.Range(config.popVolumeRange.x, config.popVolumeRange.y);
            source.pitch = Random.Range(config.popPitchRange.x, config.popPitchRange.y);
            source.Play();
            PopsPlayed++;
        }
    }
}

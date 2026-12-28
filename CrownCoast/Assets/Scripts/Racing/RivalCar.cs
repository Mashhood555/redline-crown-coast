using System.Collections.Generic;
using Redline.Vehicle;
using UnityEngine;

namespace Redline.Racing
{
    /// <summary>One pooled rival: its own paint instances and a two-loop 3D engine sound.</summary>
    public class RivalCar : MonoBehaviour
    {
        public VehicleController car;
        public VehicleInput input;
        public RivalDriver driver;
        [SerializeField] Renderer[] body;
        [Tooltip("The shared paint materials, replaced by per-car copies.")]
        [SerializeField] Material[] paint;
        [SerializeField] AudioSource engineLow, engineHigh;
        [SerializeField] float lowRpm = 3000f, highRpm = 6500f, volume = 0.45f;

        readonly List<Material> instances = new List<Material>();
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        public void ApplyColour(Color colour)
        {
            if (instances.Count == 0)
            {
                foreach (Material shared in paint) instances.Add(new Material(shared) { name = shared.name + " (rival)" });
                foreach (Renderer renderer in body)
                {
                    Material[] materials = renderer.sharedMaterials;
                    for (int m = 0; m < materials.Length; m++)
                    {
                        int index = System.Array.IndexOf(paint, materials[m]);
                        if (index >= 0) materials[m] = instances[index];
                    }
                    renderer.sharedMaterials = materials;
                }
            }
            foreach (Material material in instances) material.SetColor(BaseColor, colour);
        }

        void OnEnable()
        {
            if (engineLow != null) engineLow.Play();
            if (engineHigh != null) engineHigh.Play();
        }

        void Update()
        {
            float rpm = car.Rpm;
            float mix = Mathf.InverseLerp(lowRpm, highRpm, rpm);
            float level = volume * Mathf.Lerp(0.6f, 1f, car.DriveInput);
            engineLow.pitch = Mathf.Clamp(rpm / lowRpm, 0.3f, 2.5f);
            engineHigh.pitch = Mathf.Clamp(rpm / highRpm, 0.3f, 1.6f);
            engineLow.volume = Mathf.Cos(mix * Mathf.PI * 0.5f) * level;
            engineHigh.volume = Mathf.Sin(mix * Mathf.PI * 0.5f) * level;
        }

        void OnDestroy()
        {
            foreach (Material material in instances) Destroy(material);
        }
    }
}

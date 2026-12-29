using System;
using Redline.Racing;
using Redline.Vehicle;
using UnityEngine;

namespace Redline.Police
{
    /// <summary>The police parts of a car: the flashing bar, the siren and hits from other cars.</summary>
    public class PoliceCar : MonoBehaviour
    {
        const float FlashPeriod = 1f;           // one red and one blue flash a second

        public VehicleController car;
        public VehicleInput input;
        public PoliceDriver driver;
        [SerializeField] Renderer bar;
        [SerializeField] int redSlot = 1, blueSlot = 2;
        [SerializeField] AudioSource siren;

        static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        static readonly Color Red = new Color(4f, 0.05f, 0.05f), Blue = new Color(0.05f, 0.2f, 5f);
        MaterialPropertyBlock block;
        int shown = -1;

        /// <summary>Lights (and a claim on a siren) while chasing.</summary>
        public bool Lights { get; set; }
        public bool SirenPlaying => siren.isPlaying;
        /// <summary>0 off, 1 red lit, 2 blue lit.</summary>
        public int Lit => shown < 0 ? 0 : shown;

        public event Action<PoliceCar, Collision> Hit;

        public void Siren(bool on)
        {
            if (on && !siren.isPlaying) siren.Play();
            else if (!on && siren.isPlaying) siren.Stop();
        }

        void OnEnable() => shown = -1;

        void OnDisable()
        {
            Lights = false;
            Siren(false);
        }

        void Update()
        {
            int now = !Lights ? 0 : Mathf.Repeat(Time.time, FlashPeriod) < FlashPeriod * 0.5f ? 1 : 2;
            if (now == shown) return;
            shown = now;
            if (block == null) block = new MaterialPropertyBlock();
            Paint(redSlot, now == 1 ? Red : Color.black);
            Paint(blueSlot, now == 2 ? Blue : Color.black);
        }

        void Paint(int slot, Color colour)
        {
            block.SetColor(Emission, colour);
            bar.SetPropertyBlock(block, slot);
        }

        void OnCollisionEnter(Collision collision)
        {
            if (collision.rigidbody != null && collision.relativeVelocity.magnitude > 1.5f) Hit?.Invoke(this, collision);
        }
    }
}

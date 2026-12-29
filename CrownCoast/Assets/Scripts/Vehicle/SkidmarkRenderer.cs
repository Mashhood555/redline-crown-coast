using UnityEngine;
using UnityEngine.Rendering;

namespace Redline.Vehicle
{
    /// <summary>
    /// Tyre marks for all four wheels in one shared mesh. Each section is a quad written into a ring buffer,
    /// so the oldest marks disappear first and nothing is allocated after Awake.
    /// </summary>
    public class SkidmarkRenderer : MonoBehaviour
    {
        const float BreakDistance = 2f;   // a bigger jump is a teleport, not a skid

        [SerializeField] VehicleController vehicle;
        [SerializeField] WheelCollider[] wheels = new WheelCollider[4];   // FL, FR, RL, RR
        [SerializeField] Material material;
        [Tooltip("Sections kept; the oldest mark is overwritten first.")]
        [SerializeField] int maxSections = 2000;

        struct Trail
        {
            public bool active;
            public Vector3 point, left, right;
            public Color32 color;
        }

        readonly Trail[] trails = new Trail[4];
        readonly float[] intensities = new float[4];
        Vector3[] vertices;
        Color32[] colors;
        Mesh mesh;
        GameObject meshObject;
        int next;
        bool dirty;

        /// <summary>Total sections written since the car was created (keeps counting after the ring wraps).</summary>
        public int SectionsWritten { get; private set; }
        /// <summary>How hard this wheel (FL, FR, RL, RR) is skidding, 0..1. Also drives the tyre squeal.</summary>
        public float WheelIntensity(int wheel) => intensities[wheel];

        void Awake()
        {
            vertices = new Vector3[maxSections * 4];
            colors = new Color32[maxSections * 4];
            var triangles = new int[maxSections * 6];
            for (int i = 0; i < maxSections; i++)
            {
                int v = i * 4, t = i * 6;
                triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
            }

            mesh = new Mesh { name = "Skidmarks" };
            mesh.MarkDynamic();
            mesh.vertices = vertices;
            mesh.colors32 = colors;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);   // fixed: never recalculated

            // World-space geometry, so it lives outside the car's hierarchy.
            meshObject = new GameObject("Skidmarks", typeof(MeshFilter), typeof(MeshRenderer));
            meshObject.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = meshObject.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        public int MaxSections => maxSections;

        /// <summary>Wipes every mark: for a car that is put away.</summary>
        public void Clear()
        {
            for (int i = 0; i < trails.Length; i++) { trails[i].active = false; intensities[i] = 0f; }
            if (mesh == null) return;
            System.Array.Clear(vertices, 0, vertices.Length);
            System.Array.Clear(colors, 0, colors.Length);
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            next = 0;
            dirty = false;
            SectionsWritten = 0;
        }

        void OnDestroy()
        {
            if (meshObject != null) Destroy(meshObject);
            if (mesh != null) Destroy(mesh);
        }

        void FixedUpdate()
        {
            VehicleConfig cfg = vehicle.Config;
            for (int i = 0; i < 4; i++)
            {
                WheelCollider wheel = wheels[i];
                if (!wheel.enabled || !wheel.GetGroundHit(out WheelHit hit)) { intensities[i] = 0f; trails[i].active = false; continue; }

                float intensity = intensities[i] = Intensity(cfg, wheel, hit);
                if (intensity <= 0f) { trails[i].active = false; continue; }

                Vector3 point = hit.point + hit.normal * cfg.skidLift;
                float grass = vehicle.WheelGrass(i);
                Color32 color = Color32.Lerp(new Color32(1, 1, 1, 255), cfg.grassSkidColor, grass);
                color.a = (byte)(255f * intensity * cfg.skidMaxOpacity * Mathf.Lerp(1f, cfg.grassSkidOpacity, grass));
                float halfWidth = 0.5f * (i < 2 ? cfg.skidFrontWidth : cfg.skidRearWidth);

                ref Trail trail = ref trails[i];
                Vector3 step = point - trail.point;
                float distance = step.magnitude;
                if (!trail.active || distance > BreakDistance)
                {
                    Vector3 side = Vector3.Cross(hit.normal, hit.forwardDir).normalized * halfWidth;
                    trail = new Trail { active = true, point = point, left = point - side, right = point + side, color = color };
                    continue;
                }
                if (distance < cfg.skidSectionLength) continue;

                Vector3 across = Vector3.Cross(hit.normal, step / distance).normalized * halfWidth;
                // Keep the edges on the same sides when the travel direction reverses.
                if (Vector3.Dot(across, trail.right - trail.left) < 0f) across = -across;
                Vector3 left = point - across, right = point + across;
                AddSection(trail.left, trail.right, left, right, trail.color, color);
                trail.point = point; trail.left = left; trail.right = right; trail.color = color;
            }

            if (dirty)
            {
                dirty = false;
                mesh.SetVertices(vertices);
                mesh.SetColors(colors);
            }
        }

        float Intensity(VehicleConfig cfg, WheelCollider wheel, WheelHit hit)
        {
            if (vehicle.Speed < 1f && Mathf.Abs(wheel.rpm) < 30f) return 0f;   // standing still
            float side = Mathf.InverseLerp(cfg.skidSideSlipStart, cfg.skidSideSlipFull, Mathf.Abs(hit.sidewaysSlip));
            float moveSign = vehicle.ForwardSpeed >= 0f ? 1f : -1f;
            bool braking = wheel.brakeTorque > 1f;
            float along = braking
                ? Mathf.InverseLerp(cfg.skidBrakeSlipStart, cfg.skidBrakeSlipFull, -hit.forwardSlip * moveSign)
                : Mathf.InverseLerp(cfg.skidSpinSlipStart, cfg.skidSpinSlipFull, Mathf.Abs(hit.forwardSlip));
            return Mathf.Max(side, along);
        }

        void AddSection(Vector3 l0, Vector3 r0, Vector3 l1, Vector3 r1, Color32 c0, Color32 c1)
        {
            int v = next * 4;
            vertices[v] = l0; vertices[v + 1] = r0; vertices[v + 2] = l1; vertices[v + 3] = r1;
            colors[v] = c0; colors[v + 1] = c0; colors[v + 2] = c1; colors[v + 3] = c1;
            next = (next + 1) % maxSections;
            SectionsWritten++;
            dirty = true;
        }
    }
}

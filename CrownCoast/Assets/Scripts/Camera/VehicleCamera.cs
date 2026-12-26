using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>
    /// Single camera with chase and cockpit views (C switches). Runs in LateUpdate, after the
    /// Rigidbody has been interpolated, so it does not jitter.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(100)]
    public class VehicleCamera : MonoBehaviour
    {
        public enum View { Chase, Cockpit }

        [Header("References")]
        [SerializeField] VehicleController vehicle;
        [SerializeField] VehicleInput input;
        [SerializeField] Transform cockpitAnchor;

        [Header("Chase")]
        [SerializeField] float distance = 5.5f;
        [SerializeField] float height = 1.6f;
        [SerializeField] float lookHeight = 1.1f;
        [SerializeField] float lookAhead = 3f;
        [SerializeField] float headingSmoothTime = 0.2f;
        [Tooltip("How much the camera swings toward the velocity direction while sliding (0-1).")]
        [Range(0f, 1f)] [SerializeField] float velocityFollow = 0.5f;
        [SerializeField] float chaseFov = 60f;
        [SerializeField] float highSpeedFov = 75f;
        [SerializeField] float highSpeedKmh = 220f;
        [SerializeField] float chaseNearClip = 0.3f;
        [Header("Chase collision")]
        [SerializeField] float collisionRadius = 0.3f;
        [SerializeField] LayerMask collisionMask = ~0;

        [Header("Cockpit")]
        [SerializeField] float cockpitPitchDown = 6f;
        [SerializeField] float cockpitFov = 65f;
        [SerializeField] float cockpitNearClip = 0.05f;

        Camera cam;
        View view = View.Chase;
        float headingYaw, headingVel;
        float collisionFraction = 1f;
        float fov;
        readonly RaycastHit[] hits = new RaycastHit[8];

        public View CurrentView => view;

        void Awake() => cam = GetComponent<Camera>();

        void OnEnable() => SnapToVehicle();

        public void ToggleView()
        {
            view = view == View.Chase ? View.Cockpit : View.Chase;
            SnapToVehicle();
        }

        void SnapToVehicle()
        {
            if (cam == null) cam = GetComponent<Camera>();
            Vector3 fwd = Vector3.ProjectOnPlane(vehicle.transform.forward, Vector3.up);
            headingYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            headingVel = 0f;
            collisionFraction = 1f;
            fov = view == View.Chase ? chaseFov : cockpitFov;
            cam.nearClipPlane = view == View.Chase ? chaseNearClip : cockpitNearClip;
            cam.fieldOfView = fov;
        }

        void LateUpdate()
        {
            if (input.CameraTogglePressed) ToggleView();
            if (view == View.Cockpit) UpdateCockpit();
            else UpdateChase(Time.deltaTime);
        }

        void UpdateCockpit()
        {
            transform.SetPositionAndRotation(cockpitAnchor.position, cockpitAnchor.rotation * Quaternion.Euler(cockpitPitchDown, 0f, 0f));
        }

        void UpdateChase(float dt)
        {
            Transform car = vehicle.transform;
            Vector3 carPos = car.position;
            Vector3 vel = vehicle.Body.linearVelocity;
            Vector3 flatVel = Vector3.ProjectOnPlane(vel, Vector3.up);
            Vector3 carFwd = Vector3.ProjectOnPlane(car.forward, Vector3.up).normalized;

            // Heading: the car's nose, swung partly toward the direction of travel when sliding forwards.
            Vector3 desired = carFwd;
            float speed = flatVel.magnitude;
            if (speed > 4f && Vector3.Dot(flatVel, carFwd) > 0f)
            {
                float follow = velocityFollow * Mathf.Clamp01((speed - 4f) / 8f);
                desired = Vector3.Slerp(carFwd, flatVel / speed, follow);
            }
            float targetYaw = Mathf.Atan2(desired.x, desired.z) * Mathf.Rad2Deg;
            headingYaw = Mathf.SmoothDampAngle(headingYaw, targetYaw, ref headingVel, headingSmoothTime, Mathf.Infinity, dt);
            Quaternion headingRot = Quaternion.Euler(0f, headingYaw, 0f);
            Vector3 heading = headingRot * Vector3.forward;

            // Desired position, then pull it in if geometry (other than the car) is in the way.
            Vector3 pivot = carPos + Vector3.up * lookHeight;
            Vector3 desiredPos = carPos - heading * distance + Vector3.up * height;
            Vector3 toCam = desiredPos - pivot;
            float fullDist = toCam.magnitude;
            Vector3 dir = toCam / fullDist;

            float targetFraction = 1f;
            int count = Physics.SphereCastNonAlloc(pivot, collisionRadius, dir, hits, fullDist, collisionMask, QueryTriggerInteraction.Ignore);
            float nearest = fullDist;
            for (int i = 0; i < count; i++)
            {
                Rigidbody rb = hits[i].collider.attachedRigidbody;
                if (rb != null && rb == vehicle.Body) continue;   // ignore the car itself
                if (hits[i].distance < nearest) nearest = hits[i].distance;
            }
            if (nearest < fullDist) targetFraction = Mathf.Clamp01(nearest / fullDist);

            // Come in instantly, ease back out.
            collisionFraction = targetFraction < collisionFraction
                ? targetFraction
                : Mathf.Lerp(collisionFraction, targetFraction, 1f - Mathf.Exp(-4f * dt));

            Vector3 camPos = pivot + toCam * collisionFraction;
            Vector3 lookTarget = carPos + Vector3.up * lookHeight + heading * lookAhead;
            transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(lookTarget - camPos, Vector3.up));

            float targetFov = Mathf.Lerp(chaseFov, highSpeedFov, Mathf.SmoothStep(0f, 1f, vehicle.SpeedKmh / highSpeedKmh));
            fov = Mathf.Lerp(fov, targetFov, 1f - Mathf.Exp(-3f * dt));
            cam.fieldOfView = fov;
        }
    }
}

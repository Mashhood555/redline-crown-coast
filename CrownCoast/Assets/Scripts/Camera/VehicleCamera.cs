using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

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
        [Tooltip("Global volume with a Motion Blur override; its intensity follows speed.")]
        [SerializeField] Volume speedBlurVolume;

        [Header("Chase")]
        [SerializeField] float distance = 5.5f;
        [Tooltip("Camera height above the car, at every speed.")]
        [SerializeField] float chaseHeight = 2.1f;
        [Tooltip("Never closer to the ground under the camera than this.")]
        [SerializeField] float minGroundClearance = 1.2f;
        [Tooltip("The look point: this far ahead of the car and this high above it.")]
        [SerializeField] float lookPointAhead = 9f;
        [SerializeField] float lookPointHeight = 0.6f;
        [Tooltip("Roof of the car: height and front end in car space. It is kept below the middle of the screen.")]
        [SerializeField] float roofHeight = 1.15f;
        [SerializeField] float roofFront = 0.6f;
        [Tooltip("Smallest angle between the middle of the screen and the roof (degrees).")]
        [SerializeField] float roofMargin = 1.5f;
        [SerializeField] float headingSmoothTime = 0.2f;
        [Tooltip("How much the camera swings toward the velocity direction while sliding (0-1).")]
        [Range(0f, 1f)] [SerializeField] float velocityFollow = 0.5f;
        [SerializeField] float chaseNearClip = 0.3f;
        [Header("Chase collision")]
        [SerializeField] float collisionRadius = 0.3f;
        [Tooltip("Height of the point the camera must be able to see back from.")]
        [SerializeField] float collisionPivotHeight = 1.6f;
        [Tooltip("Extra height when an obstacle pushes the camera all the way in.")]
        [SerializeField] float obstacleRaise = 0.6f;
        [SerializeField] float minDistance = 1.5f;
        [SerializeField] LayerMask collisionMask = ~0;

        [Header("Cockpit")]
        [SerializeField] float cockpitPitchDown = 6f;
        [SerializeField] float cockpitNearClip = 0.05f;

        Camera cam;
        View view = View.Chase;
        float headingYaw, headingVel;
        float collisionFraction = 1f;
        float fov;
        float slope;           // smoothed rise per metre of the car's nose
        float lastForwardSpeed, smoothedAccel;
        MotionBlur motionBlur;
        readonly RaycastHit[] hits = new RaycastHit[8];

        public View CurrentView => view;
        /// <summary>Player settings.</summary>
        public bool ShakeEnabled { get; set; } = true;
        public bool MotionBlurEnabled { get; set; } = true;
        /// <summary>For the camera tests: how far out the chase camera is (1 = not pulled in), and what pulled it in.</summary>
        public float CollisionFraction => collisionFraction;
        public Collider Obstacle { get; private set; }

        public float MotionBlurAmount => motionBlur != null ? motionBlur.intensity.value : 0f;

        void Awake()
        {
            cam = GetComponent<Camera>();
            // volume.profile is a runtime copy, so the asset on disk is never touched.
            if (speedBlurVolume != null && speedBlurVolume.profile.TryGet(out motionBlur))
                motionBlur.intensity.Override(0f);
        }

        void OnEnable() => SnapToVehicle();

        void OnDisable()
        {
            if (motionBlur != null) motionBlur.intensity.value = 0f;
        }

        /// <summary>Jumps behind the car, after it has been moved.</summary>
        public void Snap() => SnapToVehicle();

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
            slope = Slope();
            fov = TargetFov();
            lastForwardSpeed = vehicle.Body != null ? vehicle.ForwardSpeed : 0f;
            smoothedAccel = 0f;
            cam.nearClipPlane = view == View.Chase ? chaseNearClip : cockpitNearClip;
            cam.fieldOfView = fov;
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;   // paused: hold the picture
            if (input.CameraTogglePressed) ToggleView();
            if (view == View.Cockpit) UpdateCockpit();
            else UpdateChase(dt);

            fov = Mathf.Lerp(fov, TargetFov(), 1f - Mathf.Exp(-3f * dt));
            cam.fieldOfView = fov;
            ApplyShake();
            VehicleConfig cfg = vehicle.Config;
            if (motionBlur != null)
                motionBlur.intensity.value = (MotionBlurEnabled ? cfg.motionBlurIntensity : 0f)
                    * Mathf.InverseLerp(cfg.motionBlurStartKmh, cfg.motionBlurFullKmh, vehicle.SpeedKmh);
        }

        float TargetFov()
        {
            VehicleConfig cfg = vehicle.Config;
            float t = Mathf.Clamp01(cfg.speedFovCurve.Evaluate(vehicle.SpeedKmh));
            return view == View.Chase
                ? Mathf.Lerp(cfg.chaseFovMin, cfg.chaseFovMax, t)
                : Mathf.Lerp(cfg.cockpitFovMin, cfg.cockpitFovMax, t);
        }

        void ApplyShake()
        {
            VehicleConfig cfg = vehicle.Config;
            float amount = Mathf.InverseLerp(cfg.shakeStartKmh, cfg.shakeFullKmh, vehicle.SpeedKmh)
                           * (view == View.Chase ? cfg.chaseShake : cfg.cockpitShake);
            if (!ShakeEnabled || amount <= 0f) return;
            float t = Time.time * cfg.shakeFrequency;
            var offset = new Vector3(Mathf.PerlinNoise(t, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, t) - 0.5f, 0f);
            transform.position += transform.rotation * (offset * (2f * amount));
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

            // Hang back under acceleration and close in under braking; both fade out again.
            VehicleConfig cfg = vehicle.Config;
            float accel = Mathf.Clamp((vehicle.ForwardSpeed - lastForwardSpeed) / dt, -20f, 20f);
            lastForwardSpeed = vehicle.ForwardSpeed;
            smoothedAccel = Mathf.Lerp(smoothedAccel, accel, 1f - Mathf.Exp(-4f * dt));
            float back = distance + Mathf.Clamp(smoothedAccel * cfg.chaseAccelPull, -cfg.chaseMaxPushIn, cfg.chaseMaxPullBack);

            // Is geometry (other than the car, and never a trigger) between the car and the camera?
            Vector3 pivot = carPos + Vector3.up * collisionPivotHeight;
            Vector3 toCam = carPos - heading * back + Vector3.up * chaseHeight - pivot;
            float fullDist = toCam.magnitude;
            int count = Physics.SphereCastNonAlloc(pivot, collisionRadius, toCam / fullDist, hits, fullDist, collisionMask, QueryTriggerInteraction.Ignore);
            float nearest = fullDist;
            Obstacle = null;
            for (int i = 0; i < count; i++)
            {
                if (hits[i].collider.attachedRigidbody == vehicle.Body) continue;
                if (hits[i].distance < nearest) { nearest = hits[i].distance; Obstacle = hits[i].collider; }
            }
            float targetFraction = Mathf.Clamp01(nearest / fullDist);

            // Come in instantly, ease back out.
            collisionFraction = targetFraction < collisionFraction
                ? targetFraction
                : Mathf.Lerp(collisionFraction, targetFraction, 1f - Mathf.Exp(-4f * dt));

            // Blocked: closer and a little higher, never lower.
            Vector3 camPos = carPos - heading * Mathf.Max(minDistance, back * collisionFraction)
                             + Vector3.up * (chaseHeight + obstacleRaise * (1f - collisionFraction));
            // On a downhill the ground behind rises toward the camera.
            float ground = GroundBelow(camPos);
            if (camPos.y < ground + minGroundClearance) camPos.y = ground + minGroundClearance;

            slope = Mathf.Lerp(slope, Slope(), 1f - Mathf.Exp(-4f * dt));
            Vector3 lookTarget = carPos + heading * lookPointAhead + Vector3.up * (lookPointHeight + slope * lookPointAhead);
            Vector3 look = lookTarget - camPos;
            float flat = new Vector2(look.x, look.z).magnitude;
            // Degrees below the horizon; never so far down that the roof reaches the middle of the screen.
            float pitch = Mathf.Min(Mathf.Atan2(-look.y, flat) * Mathf.Rad2Deg, RoofAngle(camPos) - roofMargin);
            float yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
            transform.SetPositionAndRotation(camPos, Quaternion.Euler(pitch, yaw, 0f));
        }

        float Slope()
        {
            Vector3 f = vehicle.transform.forward;
            return Mathf.Clamp(f.y / Mathf.Max(0.1f, new Vector2(f.x, f.z).magnitude), -0.15f, 0.15f);
        }

        /// <summary>How far below the horizon the highest part of the car is seen from a point (degrees).</summary>
        float RoofAngle(Vector3 from)
        {
            float angle = 90f;
            for (int end = -1; end <= 1; end += 2)
            {
                Vector3 to = vehicle.transform.TransformPoint(0f, roofHeight, end * roofFront) - from;
                angle = Mathf.Min(angle, Mathf.Atan2(-to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg);
            }
            return angle;
        }

        /// <summary>Height of the ground under a point, or very low if there is none. The car and triggers do not count.</summary>
        float GroundBelow(Vector3 point)
        {
            const float above = 1.5f;
            int count = Physics.RaycastNonAlloc(point + Vector3.up * above, Vector3.down, hits, above + minGroundClearance + 1f,
                                                collisionMask, QueryTriggerInteraction.Ignore);
            float ground = float.MinValue;
            for (int i = 0; i < count; i++)
                if (hits[i].collider.attachedRigidbody != vehicle.Body) ground = Mathf.Max(ground, hits[i].point.y);
            return ground;
        }
    }
}

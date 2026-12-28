using UnityEngine;
using UnityEngine.InputSystem;

namespace Redline.Vehicle
{
    /// <summary>
    /// Driving input (Input System actions built in code, keyboard + gamepad).
    /// A scripted override can replace the player's input for automated tests.
    /// </summary>
    public class VehicleInput : MonoBehaviour
    {
        InputAction throttleAction, brakeAction, steerAction, handbrakeAction;
        InputAction resetAction, cameraAction, debugAction;

        bool overrideActive;
        float ovThrottle, ovBrake, ovSteer;
        bool ovHandbrake;

        public float Throttle => Held ? 0f : overrideActive ? ovThrottle : throttleAction.ReadValue<float>();
        public float Brake => Held ? 0f : overrideActive ? ovBrake : brakeAction.ReadValue<float>();
        /// <summary>Raw steering, -1 (left) to +1 (right). Smoothing happens in the controller.</summary>
        public float Steer => Held ? 0f : overrideActive ? ovSteer : steerAction.ReadValue<float>();
        public bool Handbrake => Held || (overrideActive ? ovHandbrake : handbrakeAction.IsPressed());

        public bool ResetPressed => !Blocked && resetAction.WasPressedThisFrame();
        public bool CameraTogglePressed => !Blocked && cameraAction.WasPressedThisFrame();
        public bool DebugTogglePressed => !Blocked && debugAction.WasPressedThisFrame();

        public bool OverrideActive => overrideActive;
        /// <summary>Holds the car for a race countdown: no throttle, brake or steering, handbrake on.</summary>
        public bool Locked { get; set; }
        /// <summary>A menu is open: nothing reaches the car and the handbrake holds it.</summary>
        public bool Blocked { get; set; }
        bool Held => Locked || Blocked;

        /// <summary>Replaces player input until ClearOverride is called (used by tests).</summary>
        public void SetOverride(float throttle, float brake, float steer, bool handbrake)
        {
            overrideActive = true;
            ovThrottle = Mathf.Clamp01(throttle);
            ovBrake = Mathf.Clamp01(brake);
            ovSteer = Mathf.Clamp(steer, -1f, 1f);
            ovHandbrake = handbrake;
        }

        public void ClearOverride() => overrideActive = false;

        void Awake() => CreateActions();

        void CreateActions()
        {
            throttleAction = new InputAction("Throttle", InputActionType.Value);
            throttleAction.AddBinding("<Keyboard>/w");
            throttleAction.AddBinding("<Gamepad>/rightTrigger");

            brakeAction = new InputAction("Brake", InputActionType.Value);
            brakeAction.AddBinding("<Keyboard>/s");
            brakeAction.AddBinding("<Gamepad>/leftTrigger");

            steerAction = new InputAction("Steer", InputActionType.Value);
            steerAction.AddCompositeBinding("1DAxis")
                .With("Negative", "<Keyboard>/a")
                .With("Positive", "<Keyboard>/d");
            steerAction.AddBinding("<Gamepad>/leftStick/x", processors: "axisDeadzone(min=0.1,max=0.95)");

            handbrakeAction = new InputAction("Handbrake", InputActionType.Button);
            handbrakeAction.AddBinding("<Keyboard>/space");
            handbrakeAction.AddBinding("<Gamepad>/buttonSouth");

            resetAction = new InputAction("Reset", InputActionType.Button);
            resetAction.AddBinding("<Keyboard>/r");
            resetAction.AddBinding("<Gamepad>/buttonNorth");

            cameraAction = new InputAction("CameraSwitch", InputActionType.Button);
            cameraAction.AddBinding("<Keyboard>/c");
            cameraAction.AddBinding("<Gamepad>/rightStickPress");

            debugAction = new InputAction("DebugToggle", InputActionType.Button);
            debugAction.AddBinding("<Keyboard>/f1");
        }

        void OnEnable()
        {
            if (throttleAction == null) CreateActions();   // lost in a script reload during Play Mode
            throttleAction.Enable(); brakeAction.Enable(); steerAction.Enable(); handbrakeAction.Enable();
            resetAction.Enable(); cameraAction.Enable(); debugAction.Enable();
        }

        void OnDisable()
        {
            throttleAction.Disable(); brakeAction.Disable(); steerAction.Disable(); handbrakeAction.Disable();
            resetAction.Disable(); cameraAction.Disable(); debugAction.Disable();
        }

        void OnDestroy()
        {
            throttleAction.Dispose(); brakeAction.Dispose(); steerAction.Dispose(); handbrakeAction.Dispose();
            resetAction.Dispose(); cameraAction.Dispose(); debugAction.Dispose();
        }
    }
}

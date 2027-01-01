using System;
using System.Collections;
using System.IO;
using Redline.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>
    /// Photo mode, opened from the pause menu: the game stays frozen while a free camera looks around the car,
    /// with zoom, focus blur and the time of day, and saves what it sees as a PNG.
    /// </summary>
    public partial class GameMenu
    {
        const float PhotoSpeed = 6f, PhotoFastSpeed = 18f;   // metres a second
        const float PhotoTurn = 90f;                          // degrees a second on keys and stick
        const float PhotoRange = 40f;                         // furthest the camera goes from the car
        const float PhotoMinFov = 15f, PhotoMaxFov = 80f;

        [SerializeField] Atmosphere atmosphere;
        [Tooltip("Disabled volume with depth of field, switched on by photo mode's focus blur.")]
        [SerializeField] Volume focusVolume;

        bool photo, photoOverlay, photoSaving;
        float photoYaw, photoPitch, photoFov, photoFocus, chaseFov;
        Vector3 chasePosition;
        Quaternion chaseRotation;
        TextMeshProUGUI photoStatus;

        /// <summary>The last picture saved, for the tests.</summary>
        public string LastPhoto { get; private set; }

        public static string PhotoFolder => Path.Combine(Application.persistentDataPath, "Photos");

        void StartPhoto()
        {
            photo = true;
            photoOverlay = true;
            view.transform.GetPositionAndRotation(out chasePosition, out chaseRotation);
            chaseFov = photoFov = view.fieldOfView;
            photoYaw = view.transform.eulerAngles.y;
            photoPitch = Mathf.DeltaAngle(0f, view.transform.eulerAngles.x);
            photoFocus = Vector3.Distance(view.transform.position, car.transform.position);
            LastPhoto = null;
            Open(MenuPage.Photo);
        }

        void EndPhoto()
        {
            if (!photo) return;
            photo = false;
            SetFocusBlur(false);
            view.transform.SetPositionAndRotation(chasePosition, chaseRotation);
            view.fieldOfView = chaseFov;
            hud.Visible = false;
            if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = true;
            // Back to the time of day chosen in the settings.
            ApplyTime();
        }

        void PhotoPage()
        {
            // The keys move the camera here, so they must not also walk through the buttons.
            if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = false;
            dim.SetActive(false);
            follow.enabled = false;

            RectTransform panel = UiKit.Centre("Panel", content, -730f, 0f, 420f, 900f);
            UiKit.Image(panel, UiKit.Rounded, UiKit.Panel);
            UiKit.Text(UiKit.Centre("Heading", panel, 0f, 394f, 380f, 60f), font, 40f, UiKit.White).text = "PHOTO MODE";
            UiKit.Image(UiKit.Centre("Rule", panel, 0f, 352f, 200f, 5f), null, UiKit.Red);

            Button(panel, "Save photo", 0f, 296f, 360f, 62f, SavePhoto);
            Button(panel, "Zoom in", -92f, 222f, 176f, 58f, () => Zoom(-5f));
            Button(panel, "Zoom out", 92f, 222f, 176f, 58f, () => Zoom(5f));
            Button(panel, FocusBlurOn ? "Focus blur: on" : "Focus blur: off", 0f, 152f, 360f, 58f, ToggleFocusBlur);
            Button(panel, "Nearer", -92f, 82f, 176f, 58f, () => Focus(0.8f));
            Button(panel, "Further", 92f, 82f, 176f, 58f, () => Focus(1.25f));
            Button(panel, "Time: " + atmosphere.Time, 0f, 12f, 360f, 58f, NextPhotoTime);
            Button(panel, hud.Visible ? "Game HUD: on" : "Game HUD: off", 0f, -58f, 360f, 58f, () =>
            {
                hud.Visible = !hud.Visible;
                Show(MenuPage.Photo, 0);
            });

            var help = UiKit.Text(UiKit.Centre("Help", panel, 0f, -208f, 380f, 200f), font, 20f, UiKit.White);
            help.fontStyle = FontStyles.Normal;
            help.text = "WASD move  ·  Q / E down, up\nArrows or right drag: look\nWheel zoom  ·  Shift faster\n"
                + "B blur  ·  [ ] focus  ·  T time\nH hide this panel  ·  Enter save\nPad: sticks, triggers, A save, Y hide";
            photoStatus = UiKit.Text(UiKit.Centre("Status", panel, 0f, -340f, 390f, 50f), font, 17f, UiKit.Red);
            photoStatus.textWrappingMode = TextWrappingModes.Normal;
            photoStatus.text = LastPhoto != null ? "Saved " + Path.GetFileName(LastPhoto) + " in the Photos folder" : "";
            BackButton(panel);
            content.gameObject.SetActive(photoOverlay);
        }

        bool FocusBlurOn => focusVolume != null && focusVolume.enabled;

        void SetFocusBlur(bool on)
        {
            if (focusVolume == null) return;
            focusVolume.enabled = on;
            if (on && focusVolume.profile.TryGet(out DepthOfField blur)) blur.focusDistance.Override(photoFocus);
        }

        void ToggleFocusBlur()
        {
            SetFocusBlur(!FocusBlurOn);
            Show(MenuPage.Photo, 0);
        }

        void Focus(float factor)
        {
            photoFocus = Mathf.Clamp(photoFocus * factor, 0.5f, 200f);
            SetFocusBlur(true);
            Show(MenuPage.Photo, 0);
        }

        void Zoom(float degrees) => photoFov = Mathf.Clamp(photoFov + degrees, PhotoMinFov, PhotoMaxFov);

        void NextPhotoTime()
        {
            atmosphere.Apply((TimeOfDay)(((int)atmosphere.Time + 1) % 3));
            Show(MenuPage.Photo, 0);
        }

        /// <summary>Saves the next frame without the menu; the game HUD stays if it was switched on.</summary>
        public void SavePhoto()
        {
            if (photo && !photoSaving) StartCoroutine(Capture());
        }

        IEnumerator Capture()
        {
            photoSaving = true;
            canvas.SetActive(false);
            yield return new WaitForEndOfFrame();
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            canvas.SetActive(IsOpen);
            photoSaving = false;
            try
            {
                Directory.CreateDirectory(PhotoFolder);
                string path = Path.Combine(PhotoFolder, $"REDLINE_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
                File.WriteAllBytes(path, shot.EncodeToPNG());
                LastPhoto = path;
                Debug.Log("Photo saved: " + path);
                if (photoStatus != null) photoStatus.text = "Saved " + Path.GetFileName(path) + " in the Photos folder";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning("Photo not saved: " + e.Message);
                if (photoStatus != null) photoStatus.text = "Could not save the photo";
            }
            Destroy(shot);
        }

        void UpdatePhoto()
        {
            Keyboard keys = Keyboard.current;
            Gamepad pad = Gamepad.current;
            Mouse mouse = Mouse.current;
            float dt = Time.unscaledDeltaTime;

            var move = Vector3.zero;
            var turn = Vector2.zero;
            float zoom = 0f;
            bool fast = false, hide = false, save = false, blur = false, time = false;
            float focus = 1f;
            if (keys != null)
            {
                float Axis(Key plus, Key minus) => (keys[plus].isPressed ? 1f : 0f) - (keys[minus].isPressed ? 1f : 0f);
                move = new Vector3(Axis(Key.D, Key.A), Axis(Key.E, Key.Q), Axis(Key.W, Key.S));
                turn = new Vector2(Axis(Key.RightArrow, Key.LeftArrow), Axis(Key.UpArrow, Key.DownArrow)) * (PhotoTurn * dt);
                fast = keys.shiftKey.isPressed;
                hide = keys.hKey.wasPressedThisFrame;
                save = keys.enterKey.wasPressedThisFrame;
                blur = keys.bKey.wasPressedThisFrame;
                time = keys.tKey.wasPressedThisFrame;
                if (keys.leftBracketKey.wasPressedThisFrame) focus = 0.8f;
                if (keys.rightBracketKey.wasPressedThisFrame) focus = 1.25f;
            }
            if (mouse != null)
            {
                if (mouse.rightButton.isPressed) turn += mouse.delta.ReadValue() * 0.15f;
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel != 0f) zoom -= Mathf.Sign(wheel) * 3f;
            }
            if (pad != null)
            {
                Vector2 left = pad.leftStick.ReadValue();
                move += new Vector3(left.x, pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue(), left.y);
                turn += pad.rightStick.ReadValue() * (PhotoTurn * dt);
                zoom += ((pad.dpad.down.isPressed ? 1f : 0f) - (pad.dpad.up.isPressed ? 1f : 0f)) * 30f * dt;
                hide |= pad.buttonNorth.wasPressedThisFrame;
                save |= pad.buttonSouth.wasPressedThisFrame;
                blur |= pad.buttonWest.wasPressedThisFrame;
                time |= pad.dpad.right.wasPressedThisFrame;
                if (pad.leftShoulder.wasPressedThisFrame) focus = 0.8f;
                if (pad.rightShoulder.wasPressedThisFrame) focus = 1.25f;
            }

            photoYaw += turn.x;
            photoPitch = Mathf.Clamp(photoPitch - turn.y, -80f, 80f);
            Zoom(zoom);
            MovePhotoCamera(Vector3.ClampMagnitude(move, 1f) * ((fast ? PhotoFastSpeed : PhotoSpeed) * dt));
            view.fieldOfView = photoFov;

            if (hide)
            {
                photoOverlay = !photoOverlay;
                content.gameObject.SetActive(photoOverlay);
            }
            if (blur) ToggleFocusBlur();
            if (focus != 1f) Focus(focus);
            if (time) NextPhotoTime();
            if (save) SavePhoto();
        }

        // Stops at walls and the ground, and stays near the car.
        void MovePhotoCamera(Vector3 step)
        {
            var rotation = Quaternion.Euler(photoPitch, photoYaw, 0f);
            Vector3 from = view.transform.position;
            Vector3 wanted = Quaternion.Euler(0f, photoYaw, 0f) * new Vector3(step.x, 0f, step.z) + Vector3.up * step.y;
            float length = wanted.magnitude;
            if (length > 1e-5f && Physics.SphereCast(from, 0.25f, wanted / length, out RaycastHit hit, length, ~0, QueryTriggerInteraction.Ignore)
                    && hit.collider.attachedRigidbody != car.Body)
                wanted *= Mathf.Max(0f, hit.distance - 0.02f) / length;
            Vector3 centre = car.transform.position;
            view.transform.SetPositionAndRotation(centre + Vector3.ClampMagnitude(from + wanted - centre, PhotoRange), rotation);
        }
    }
}

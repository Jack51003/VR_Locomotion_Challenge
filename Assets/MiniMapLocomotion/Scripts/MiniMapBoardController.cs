using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace MiniMapLocomotion
{
    /// <summary>How the replica course on the board is rotated.</summary>
    public enum MapOrientation
    {
        /// <summary>The replica always lines up with the real world (like a compass). Tilting toward
        /// something you see in the world rolls the ball toward it. Recommended.</summary>
        WorldAligned,
        /// <summary>The replica turns with the board, like a paper map glued to it.</summary>
        BoardRelative,
    }

    /// <summary>
    /// The handheld board. Attaches itself to a controller, measures how far it is tilted away from
    /// your comfortable "neutral" grip, and turns that into a roll direction for the ball.
    ///
    /// Hierarchy this script expects (the setup menu builds it for you):
    ///   MiniMapBoard            (this script, follows the holding hand)
    ///     MapPivot              (visual board; shows the tilt relative to neutral, levels out when stabilized)
    ///       YawCompensation     (keeps the replica world-aligned in WorldAligned mode)
    ///         ReplicaRoot       (MiniMapReplica)
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class MiniMapBoardController : MonoBehaviour
    {
        [Header("Holding")]
        [Tooltip("The hand that holds the board. The other hand becomes the 'free hand' that uses sliders and knobs.")]
        [SerializeField] HandSide holdingHand = HandSide.Left;
        [Tooltip("Controller anchor to attach to. Leave empty to auto-find the OVRCameraRig controller anchor.")]
        [SerializeField] Transform handAnchorOverride;
        [Tooltip("Board position relative to the controller (meters). Z pushes it forward, away from the hand.")]
        [SerializeField] Vector3 holdLocalPosition = new Vector3(0.0f, 0.02f, 0.16f);
        [Tooltip("Board rotation relative to the controller (degrees). Only affects how it looks in the hand; tilt is measured relative to your neutral pose.")]
        [SerializeField] Vector3 holdLocalEuler = new Vector3(0f, 0f, 0f);

        [Header("Visual references")]
        [Tooltip("The visual board (frame, replica, controls). Rotated to show tilt relative to neutral.")]
        [SerializeField] Transform mapPivot;
        [Tooltip("Child of MapPivot that cancels the board's yaw in WorldAligned mode.")]
        [SerializeField] Transform yawCompensation;
        [SerializeField] MapOrientation orientation = MapOrientation.WorldAligned;

        [Header("Neutral pose (calibration)")]
        [Tooltip("Seconds after start before the neutral pose is captured (gives tracking time to settle).")]
        [SerializeField] float autoCalibrateDelay = 1.0f;
        [Tooltip("Thumbstick click on the holding hand re-captures 'neutral' = however you are holding the board right now.")]
        [SerializeField] bool thumbstickClickRecalibrates = true;

        [Header("Tilt → roll input")]
        [Tooltip("Tilts smaller than this (degrees) are ignored, so a shaky hand doesn't creep the ball.")]
        [SerializeField, Range(0f, 15f)] float tiltDeadzoneDegrees = 3f;
        [Tooltip("Tilt (degrees) that gives full input. Smaller = twitchier, larger = finer control.")]
        [SerializeField, Range(5f, 60f)] float maxTiltDegrees = 25f;
        [Tooltip("Maps 0..1 tilt (after deadzone) to 0..1 input. A curve that starts flat gives precise small movements.")]
        [SerializeField] AnimationCurve tiltResponse = new AnimationCurve(
            new Keyframe(0f, 0f, 0f, 0.6f), new Keyframe(1f, 1f, 1.6f, 0f));
        [Tooltip("Overall multiplier on the tilt input (1 = normal).")]
        [SerializeField, Range(0.1f, 3f)] float tiltSensitivity = 1f;
        [Tooltip("Seconds to smooth the input. 0 = raw (most responsive), 0.05–0.1 hides hand jitter.")]
        [SerializeField, Range(0f, 0.3f)] float inputSmoothing = 0.05f;

        [Header("Stabilization (while manipulating objects)")]
        [Tooltip("How fast the board levels out / returns (higher = snappier).")]
        [SerializeField, Range(1f, 30f)] float stabilizeBlendSpeed = 12f;
        [Tooltip("After stabilization ends, tilt input fades back in over this many seconds so you don't get launched.")]
        [SerializeField, Range(0f, 2f)] float resumeRampTime = 0.6f;

        [Header("Desktop testing (no headset)")]
        [Tooltip("WASD / arrow keys tilt the ball in the editor. Space = jump is handled by the ball.")]
        [SerializeField] bool keyboardTiltInEditor = true;

        // ---- outputs ----
        /// <summary>World-space horizontal roll direction. Length 0..tiltSensitivity.</summary>
        public Vector3 TiltWorld { get; private set; }
        /// <summary>0..1 how much the board is tilted (after deadzone and curve).</summary>
        public float TiltAmount01 { get; private set; }
        public bool IsStabilized { get; private set; }
        public HandSide HoldingHand => holdingHand;
        public HandSide FreeHand => MiniMapInput.Other(holdingHand);
        public Transform FreeHandAnchor { get; private set; }
        public Transform HandAnchor { get; private set; }
        public Transform MapPivot => mapPivot;
        public MapOrientation Orientation => orientation;

        Quaternion neutralOffset = Quaternion.identity;
        bool calibrated;
        float calibrateTimer;
        Vector3 smoothedTilt;
        Vector3 smoothVelocity;
        float resumeFactor = 1f;
        float lastYawDegrees;
        Quaternion displayRotation;

        void Start()
        {
            HandAnchor = handAnchorOverride != null ? handAnchorOverride : MiniMapInput.FindHandAnchor(holdingHand);
            FreeHandAnchor = MiniMapInput.FindHandAnchor(FreeHand);
            if (HandAnchor != null)
            {
                transform.SetParent(HandAnchor, false);
                transform.localPosition = holdLocalPosition;
                transform.localRotation = Quaternion.Euler(holdLocalEuler);
            }
            else
            {
                Debug.LogWarning("[MiniMap] No OVRCameraRig controller anchor found; the board stays where it is (desktop testing mode).", this);
            }
            calibrateTimer = autoCalibrateDelay;
            displayRotation = transform.rotation;
        }

        /// <summary>Call to make the current way you hold the board the new "flat".</summary>
        public void CalibrateNeutral()
        {
            Quaternion q = transform.rotation;
            neutralOffset = Quaternion.Inverse(YawOnly(q)) * q;
            calibrated = true;
        }

        /// <summary>Locks the board flat (true) or returns to tilt control (false).</summary>
        public void SetStabilized(bool value)
        {
            if (IsStabilized == value) return;
            IsStabilized = value;
            if (!value) resumeFactor = resumeRampTime > 0f ? 0f : 1f;
        }

        void Update()
        {
            if (!calibrated)
            {
                calibrateTimer -= Time.deltaTime;
                if (calibrateTimer <= 0f) CalibrateNeutral();
            }
            if (thumbstickClickRecalibrates && MiniMapInput.ThumbstickClickDown(holdingHand)) CalibrateNeutral();

            // Split the board's rotation into "which way it faces" (yaw) and "how it is tilted relative to neutral".
            Quaternion q = transform.rotation;
            Quaternion yaw = YawOnly(q);
            Quaternion tiltInYawFrame = Quaternion.Inverse(yaw) * q * Quaternion.Inverse(neutralOffset);
            Quaternion effective = yaw * tiltInYawFrame;

            // The board surface normal; its horizontal part points downhill.
            Vector3 up = effective * Vector3.up;
            float angle = Vector3.Angle(up, Vector3.up);
            Vector3 downhill = new Vector3(up.x, 0f, up.z);

            float amount = 0f;
            if (angle > tiltDeadzoneDegrees && downhill.sqrMagnitude > 1e-8f)
            {
                float t = Mathf.InverseLerp(tiltDeadzoneDegrees, maxTiltDegrees, angle);
                amount = Mathf.Clamp01(tiltResponse.Evaluate(t));
            }

            Vector3 raw = downhill.sqrMagnitude > 1e-8f ? downhill.normalized * amount : Vector3.zero;
            if (orientation == MapOrientation.BoardRelative)
            {
                // The replica turns with the board, so the replica's "north" is the board's forward.
                raw = Quaternion.Inverse(yaw) * raw;
            }

            raw = ApplyKeyboardTilt(raw, ref amount);

            if (IsStabilized) { raw = Vector3.zero; amount = 0f; }
            else if (resumeFactor < 1f) resumeFactor = Mathf.MoveTowards(resumeFactor, 1f, Time.deltaTime / Mathf.Max(0.01f, resumeRampTime));

            raw *= resumeFactor * tiltSensitivity;
            smoothedTilt = inputSmoothing > 0f
                ? Vector3.SmoothDamp(smoothedTilt, raw, ref smoothVelocity, inputSmoothing)
                : raw;
            TiltWorld = smoothedTilt;
            TiltAmount01 = amount * resumeFactor;

            UpdateVisuals(yaw, effective);
        }

        void UpdateVisuals(Quaternion yaw, Quaternion effective)
        {
            if (mapPivot == null) return;
            // Show tilt relative to neutral (so the board looks level when you hold it naturally),
            // or a flat board while stabilized. Slerp keeps both transitions smooth.
            Quaternion target = IsStabilized ? yaw : effective;
            float k = 1f - Mathf.Exp(-stabilizeBlendSpeed * Time.deltaTime);
            displayRotation = Quaternion.Slerp(displayRotation, target, IsStabilized || resumeFactor < 1f ? k : 1f);
            mapPivot.rotation = displayRotation;

            if (yawCompensation != null)
            {
                yawCompensation.localRotation = orientation == MapOrientation.WorldAligned
                    ? Quaternion.Inverse(YawOnly(displayRotation))
                    : Quaternion.identity;
            }
        }

        Vector3 ApplyKeyboardTilt(Vector3 tilt, ref float amount)
        {
#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
            if (!keyboardTiltInEditor || Keyboard.current == null) return tilt;
            var kb = Keyboard.current;
            Vector2 k = Vector2.zero;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) k.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) k.y -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) k.x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) k.x -= 1f;
            if (k == Vector2.zero) return tilt;
            // Relative to the camera's facing, like a normal game.
            var cam = Camera.main;
            Vector3 fwd = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            amount = 1f;
            return Vector3.ClampMagnitude(fwd * k.y + right * k.x, 1f);
#else
            return tilt;
#endif
        }

        Quaternion YawOnly(Quaternion q)
        {
            Vector3 f = q * Vector3.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-4f)
            {
                // Board pointing straight up/down: keep the last known heading.
                return Quaternion.Euler(0f, lastYawDegrees, 0f);
            }
            lastYawDegrees = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            return Quaternion.Euler(0f, lastYawDegrees, 0f);
        }

        void OnValidate()
        {
            if (maxTiltDegrees <= tiltDeadzoneDegrees + 1f) maxTiltDegrees = tiltDeadzoneDegrees + 1f;
        }
    }
}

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
    /// The board as a grabbable object. It floats in front of you until you grab it with the index
    /// trigger of one or both controllers (from anywhere by default, no need to reach it); while held
    /// it follows your controllers and its tilt rolls the ball.
    ///
    ///  - One hand: the board moves and rotates with that hand.
    ///  - Two hands: position = between the hands; the line between the hands sets roll, and the
    ///    average of the two controllers' "up" sets pitch (like holding a tray or steering wheel).
    ///  - Every grab starts level: however your hands are when you grab is "flat", so the ball never
    ///    jumps off on pickup. Thumbstick click while holding re-levels the board.
    ///  - Released: no tilt input; the board levels out and floats where you left it (it is a child of
    ///    the tracking space, so it travels with you). Too far away, or thumbstick click while not
    ///    holding it, sends it back to its dock in front of your chest.
    ///
    /// Hierarchy (the setup menu builds it):
    ///   MiniMapBoard            (this script; the physical, grabbed pose)
    ///     MapPivot              (visual board; levels out while stabilized)
    ///       YawCompensation     (keeps the replica world-aligned in WorldAligned mode)
    ///         ReplicaRoot       (MiniMapReplica)
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class MiniMapBoardController : MonoBehaviour
    {
        [Header("Grabbing")]
        [Tooltip("Controller button that grabs the board.")]
        [SerializeField] GrabButton grabButton = GrabButton.IndexTrigger;
        [Tooltip("On: pressing the button grabs the board wherever your controller is (it keeps its distance and follows the controller's movement). " +
                 "Off: the controller has to be at the board.")]
        [SerializeField] bool grabFromAnywhere = true;
        [Tooltip("Half-size (m) of the grabbable area in board space (x = width, y = depth). Matches the 0.36 x 0.28 board.")]
        [SerializeField] Vector2 grabHalfSize = new Vector2(0.18f, 0.14f);
        [Tooltip("Extra reach (m) around the board edge and above/below the board that still counts as grabbing it.")]
        [SerializeField, Range(0f, 0.2f)] float grabMargin = 0.07f;
        [Tooltip("Button value needed to grab.")]
        [SerializeField, Range(0.1f, 1f)] float grabThreshold = 0.6f;
        [Tooltip("Button value below which the controller lets go (lower than grab, so it doesn't flicker).")]
        [SerializeField, Range(0f, 0.9f)] float releaseThreshold = 0.35f;
        [SerializeField, Range(0f, 1f)] float grabHaptic = 0.3f;

        [Header("Dock (when not held)")]
        [Tooltip("Where the board waits before the first grab, relative to your head (x right, y up, z forward; heading only, not head pitch).")]
        [SerializeField] Vector3 dockOffset = new Vector3(0f, -0.45f, 0.42f);
        [Tooltip("How quickly the docked board follows your head (higher = snappier).")]
        [SerializeField, Range(1f, 20f)] float dockFollowSpeed = 6f;
        [Tooltip("Return to the dock as soon as you let go (off = it floats where you left it).")]
        [SerializeField] bool returnToDockWhenReleased = false;
        [Tooltip("A released board farther than this (m) from your head goes back to the dock.")]
        [SerializeField, Range(0.5f, 3f)] float maxFloatDistance = 1.2f;
        [Tooltip("How quickly a released board levels out.")]
        [SerializeField, Range(0.5f, 20f)] float releasedLevelSpeed = 5f;
        [Tooltip("Thumbstick click: re-level while holding, return to dock while not holding.")]
        [SerializeField] bool thumbstickClickRecalibrates = true;

        [Header("Visual references")]
        [Tooltip("The visual board (frame, replica, controls). Levels out while stabilized.")]
        [SerializeField] Transform mapPivot;
        [Tooltip("Child of MapPivot that cancels the board's yaw in WorldAligned mode.")]
        [SerializeField] Transform yawCompensation;
        [SerializeField] MapOrientation orientation = MapOrientation.WorldAligned;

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
        [Tooltip("Multiplier on tilt input while held with only one hand (one-handed tilting is less precise).")]
        [SerializeField, Range(0f, 1.5f)] float oneHandTiltScale = 1f;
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
        public bool IsHeld => held[0] || held[1];
        public bool IsTwoHanded => held[0] && held[1];
        public bool IsHeldBy(HandSide side) => held[(int)side];
        /// <summary>The hand that grabbed first (or Left when nobody holds the board). Used for haptics.</summary>
        public HandSide PrimaryHand => held[(int)firstHand] ? firstHand : (held[0] ? HandSide.Left : held[1] ? HandSide.Right : HandSide.Left);
        public Transform GetHandAnchor(HandSide side) => anchors[(int)side];
        public Transform MapPivot => mapPivot;
        public MapOrientation Orientation => orientation;

        readonly Transform[] anchors = new Transform[2];
        readonly bool[] held = new bool[2];
        readonly bool[] gripWasDown = new bool[2];
        HandSide firstHand = HandSide.Left;
        Transform head;
        bool docked = true;

        // Grab offsets in the "hand frame" (one hand's pose, or the two-hand frame).
        Quaternion rotOffset = Quaternion.identity;
        Vector3 posOffset;

        Vector3 smoothedTilt;
        Vector3 smoothVelocity;
        float resumeFactor = 1f;
        float lastYawDegrees;
        Quaternion displayRotation;

        void Start()
        {
            var rig = FindAnyObjectByType<OVRCameraRig>();
            if (rig != null)
            {
                anchors[0] = MiniMapInput.FindHandAnchor(HandSide.Left);
                anchors[1] = MiniMapInput.FindHandAnchor(HandSide.Right);
                head = rig.centerEyeAnchor;
                // Travel with the player: the rig root is moved by PlayerWorldSynchronizer.
                if (rig.trackingSpace != null) transform.SetParent(rig.trackingSpace, true);
                SnapToDock();
            }
            else
            {
                docked = false;
                Debug.LogWarning("[MiniMap] No OVRCameraRig found; the board stays where it is (desktop testing mode).", this);
            }
            displayRotation = transform.rotation;
        }

        /// <summary>Makes the board level right now, keeping your current grip as the new "flat".</summary>
        public void CalibrateNeutral()
        {
            if (!IsHeld) return;
            Quaternion level = YawOnly(transform.rotation);
            HandFrame(out _, out Quaternion frameRot);
            rotOffset = Quaternion.Inverse(frameRot) * level;
            transform.rotation = level;
        }

        /// <summary>Sends the board back to its spot in front of your chest.</summary>
        public void ReturnToDock() => docked = true;

        /// <summary>Locks the board flat (true) or returns to tilt control (false).</summary>
        public void SetStabilized(bool value)
        {
            if (IsStabilized == value) return;
            IsStabilized = value;
            if (!value) resumeFactor = resumeRampTime > 0f ? 0f : 1f;
        }

        void Update()
        {
            UpdateGrabs();

            if (thumbstickClickRecalibrates &&
                (MiniMapInput.ThumbstickClickDown(HandSide.Left) || MiniMapInput.ThumbstickClickDown(HandSide.Right)))
            {
                if (IsHeld) CalibrateNeutral();
                else ReturnToDock();
            }
        }

        // Pose and tilt run in LateUpdate, after OVRCameraRig has updated the controller anchors this frame.
        void LateUpdate()
        {
            UpdatePose();
            UpdateTilt();
        }

        // ---------------------------------------------------------------- grabbing

        void UpdateGrabs()
        {
            bool changed = false;
            for (int i = 0; i < 2; i++)
            {
                var side = (HandSide)i;
                Transform a = anchors[i];
                float grip = a != null ? MiniMapInput.GrabValue(side, grabButton) : 0f;
                bool down = grip >= grabThreshold;

                if (held[i])
                {
                    if (grip < releaseThreshold || a == null) { held[i] = false; changed = true; }
                }
                else if (down && !gripWasDown[i] && a != null && (grabFromAnywhere || HandInGrabZone(a.position))
                         && !MiniMapControl.AnyGrabbableBy(side, a.position))
                {
                    // A slider / knob under the controller wins over grabbing the board.
                    held[i] = true;
                    changed = true;
                    if (!held[1 - i]) firstHand = side;
                    docked = false;
                    HapticPulser.Pulse(side, grabHaptic, 0.05f);
                }
                gripWasDown[i] = down;
            }

            if (changed)
            {
                if (IsHeld) CaptureGrabOffsets();
                else if (returnToDockWhenReleased) docked = true;
            }
        }

        /// <summary>True when a point is on/near the board (board space box).</summary>
        public bool HandInGrabZone(Vector3 worldPos)
        {
            Vector3 local = transform.InverseTransformPoint(worldPos);
            return Mathf.Abs(local.x) <= grabHalfSize.x + grabMargin &&
                   Mathf.Abs(local.z) <= grabHalfSize.y + grabMargin &&
                   Mathf.Abs(local.y) <= grabMargin + 0.03f;
        }

        void CaptureGrabOffsets()
        {
            HandFrame(out Vector3 framePos, out Quaternion frameRot);
            Quaternion inv = Quaternion.Inverse(frameRot);
            // Start level: whatever the hands are doing now counts as "flat" (no launch on pickup).
            Quaternion boardRot = IsStabilized ? transform.rotation : YawOnly(transform.rotation);
            rotOffset = inv * boardRot;
            posOffset = inv * (transform.position - framePos);
        }

        /// <summary>Pose that the board follows: one hand's pose, or a frame built from both hands.</summary>
        void HandFrame(out Vector3 pos, out Quaternion rot)
        {
            if (IsTwoHanded)
            {
                Transform l = anchors[0], r = anchors[1];
                pos = (l.position + r.position) * 0.5f;
                Vector3 right = r.position - l.position;
                if (right.sqrMagnitude < 1e-6f) right = l.right;
                right.Normalize();
                Vector3 upHint = (l.up + r.up);
                if (upHint.sqrMagnitude < 1e-4f || Mathf.Abs(Vector3.Dot(upHint.normalized, right)) > 0.95f) upHint = Vector3.up;
                Vector3 forward = Vector3.Cross(right, upHint).normalized;
                Vector3 up = Vector3.Cross(forward, right);
                rot = Quaternion.LookRotation(forward, up);
            }
            else
            {
                Transform a = anchors[held[0] ? 0 : 1];
                pos = a.position;
                rot = a.rotation;
            }
        }

        void UpdatePose()
        {
            if (IsHeld)
            {
                HandFrame(out Vector3 framePos, out Quaternion frameRot);
                transform.SetPositionAndRotation(framePos + frameRot * posOffset, frameRot * rotOffset);
                return;
            }

            float k = 1f - Mathf.Exp(-releasedLevelSpeed * Time.deltaTime);
            if (head != null && !docked && Vector3.Distance(transform.position, head.position) > maxFloatDistance)
                docked = true;

            if (docked && head != null)
            {
                DockPose(out Vector3 p, out Quaternion r);
                float f = 1f - Mathf.Exp(-dockFollowSpeed * Time.deltaTime);
                transform.SetPositionAndRotation(Vector3.Lerp(transform.position, p, f), Quaternion.Slerp(transform.rotation, r, f));
            }
            else
            {
                // Floating: level out in place.
                transform.rotation = Quaternion.Slerp(transform.rotation, YawOnly(transform.rotation), k);
            }
        }

        void DockPose(out Vector3 pos, out Quaternion rot)
        {
            rot = YawOnly(head.rotation);
            pos = head.position + rot * dockOffset;
        }

        void SnapToDock()
        {
            if (head == null) return;
            DockPose(out Vector3 p, out Quaternion r);
            transform.SetPositionAndRotation(p, r);
        }

        // ---------------------------------------------------------------- tilt

        void UpdateTilt()
        {
            Quaternion q = transform.rotation;
            Quaternion yaw = YawOnly(q);

            // The board surface normal; its horizontal part points downhill.
            Vector3 up = q * Vector3.up;
            float angle = Vector3.Angle(up, Vector3.up);
            Vector3 downhill = new Vector3(up.x, 0f, up.z);

            float amount = 0f;
            if (IsHeld && angle > tiltDeadzoneDegrees && downhill.sqrMagnitude > 1e-8f)
            {
                float t = Mathf.InverseLerp(tiltDeadzoneDegrees, maxTiltDegrees, angle);
                amount = Mathf.Clamp01(tiltResponse.Evaluate(t));
                if (!IsTwoHanded) amount *= oneHandTiltScale;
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

            UpdateVisuals(yaw, q);
        }

        void UpdateVisuals(Quaternion yaw, Quaternion actual)
        {
            if (mapPivot == null) return;
            // While stabilized the visual board levels out (the hands keep holding the frame);
            // Slerp keeps both transitions smooth.
            Quaternion target = IsStabilized ? yaw : actual;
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

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.3f, 1f, 0.6f, 0.4f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3((grabHalfSize.x + grabMargin) * 2f, (grabMargin + 0.03f) * 2f, (grabHalfSize.y + grabMargin) * 2f));
        }
    }
}

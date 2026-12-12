using UnityEngine;
using UnityEngine.Events;

namespace MiniMapLocomotion
{
    /// <summary>
    /// Connects the board controls to movable course objects.
    ///  1. Finds the nearest <see cref="InteractableCourseObject"/> whose radius contains the ball.
    ///  2. While one is in range and you hold the board with ONE hand and rest the other hand on it
    ///     (or hold a control), the board is stabilized: it levels out and the ball is frozen,
    ///     so you can't roll off. Holding the board with both grips is always tilt/roll mode.
    ///  3. The 4 controls are bound to that object; their values move/rotate it.
    ///  4. Letting go smoothly hands control back to tilting.
    /// </summary>
    public class MiniMapInteractionController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] MiniMapBoardController board;
        [SerializeField] MiniMapBallLocomotion ball;
        [Tooltip("Bottom slider (X), right slider (Y/Z), top-left knob (yaw), bottom-left knob (pitch/roll). Channels are read from each control.")]
        [SerializeField] MiniMapControl[] controls;
        [Tooltip("Optional text on the board that tells the player what's possible.")]
        [SerializeField] TMPro.TMP_Text hintText;
        [Tooltip("Optional object (e.g. a glowing frame) shown while an object is in range.")]
        [SerializeField] GameObject inRangeIndicator;

        [Header("Touching the board")]
        [Tooltip("The hand that isn't gripping the board counts as 'touching' within this distance (m) of the board's map area.")]
        [SerializeField, Range(0.01f, 0.2f)] float touchDistance = 0.06f;
        [Tooltip("Half-size (m) of the board area that can be touched, in board space (x = width, y = depth).")]
        [SerializeField] Vector2 touchAreaHalfSize = new Vector2(0.19f, 0.15f);
        [Tooltip("Also require the grab button while touching (prevents accidental stabilization when hands are close).")]
        [SerializeField] bool requireButtonToTouch = false;
        [SerializeField] GrabButton touchButton = GrabButton.Grip;
        [Tooltip("Stabilization lasts this long (s) after the hand leaves, so brief slips don't drop you back into rolling.")]
        [SerializeField, Range(0f, 1f)] float releaseGrace = 0.2f;

        [Header("Ball")]
        [Tooltip("Restore the ball's speed after manipulating (false = it starts from rest, safer).")]
        [SerializeField] bool restoreVelocityOnResume = false;

        [Header("Events")]
        public UnityEvent<InteractableCourseObject> onTargetChanged;
        public UnityEvent onStabilizeStart;
        public UnityEvent onStabilizeEnd;

        public InteractableCourseObject Target { get; private set; }
        public bool IsStabilized { get; private set; }
        public MiniMapControl[] Controls => controls;
        /// <summary>When set (and enabled), this object is targeted instead of the nearest one.</summary>
        public InteractableCourseObject PreferredTarget { get; set; }
        /// <summary>Stabilize whenever a target is in range, without touching the board (used by the checkpoint T task).</summary>
        public bool ForceStabilize { get; set; }
        /// <summary>When not empty, shown on the board instead of the normal hint.</summary>
        public string OverrideHint { get; set; }

        float graceTimer;
        bool targetInitialized;

        void Start()
        {
            foreach (var c in controls)
            {
                if (c == null) continue;
                c.ValueChanged += OnControlValueChanged;
                c.Released += OnControlReleased;
            }
            SetTarget(null);
        }

        void OnDestroy()
        {
            foreach (var c in controls)
            {
                if (c == null) continue;
                c.ValueChanged -= OnControlValueChanged;
                c.Released -= OnControlReleased;
            }
        }

        void Update()
        {
            if (board == null || ball == null) return;

            // Don't switch targets in the middle of a manipulation.
            if (!IsStabilized) SetTarget(FindNearestTarget());

            bool engaged = Target != null && (ForceStabilize || FreeHandTouchingBoard() || AnyControlGrabbed());
            if (engaged) graceTimer = releaseGrace;
            else graceTimer -= Time.deltaTime;

            bool shouldStabilize = Target != null && graceTimer > 0f;
            if (shouldStabilize != IsStabilized) SetStabilized(shouldStabilize);

            UpdateHint();
        }

        InteractableCourseObject FindNearestTarget()
        {
            if (PreferredTarget != null && PreferredTarget.isActiveAndEnabled) return PreferredTarget;
            InteractableCourseObject best = null;
            float bestDist = float.MaxValue;
            Vector3 p = ball.transform.position;
            var list = InteractableCourseObject.All;
            for (int i = 0; i < list.Count; i++)
            {
                var o = list[i];
                if (o == null || o.IsLocked) continue;
                float d = Vector3.Distance(p, o.transform.position);
                if (d <= o.InteractionRadius && d < bestDist) { best = o; bestDist = d; }
            }
            return best;
        }

        void SetTarget(InteractableCourseObject target)
        {
            if (target == Target && targetInitialized) return;
            targetInitialized = true;
            Target = target;
            foreach (var c in controls)
            {
                if (c == null) continue;
                bool usable = target != null && target.IsChannelEnabled(c.Channel);
                c.Interactable = usable;
                if (target != null) c.SetValueWithoutNotify(target.GetNormalized(c.Channel));
            }
            if (inRangeIndicator != null) inRangeIndicator.SetActive(target != null);
            onTargetChanged?.Invoke(target);
        }

        /// <summary>Board held with exactly one hand, and the other hand resting on it (not gripping).</summary>
        bool FreeHandTouchingBoard()
        {
            if (!board.IsHeld || board.IsTwoHanded) return false;
            HandSide free = MiniMapInput.Other(board.PrimaryHand);
            Transform hand = board.GetHandAnchor(free);
            Transform pivot = board.MapPivot != null ? board.MapPivot : board.transform;
            if (hand == null) return false;
            if (requireButtonToTouch && MiniMapInput.GrabValue(free, touchButton) < 0.5f) return false;
            Vector3 local = pivot.InverseTransformPoint(hand.position);
            return Mathf.Abs(local.x) <= touchAreaHalfSize.x + touchDistance &&
                   Mathf.Abs(local.z) <= touchAreaHalfSize.y + touchDistance &&
                   local.y >= -touchDistance && local.y <= touchDistance * 2f;
        }

        bool AnyControlGrabbed()
        {
            foreach (var c in controls) if (c != null && c.IsGrabbed) return true;
            return false;
        }

        void SetStabilized(bool value)
        {
            IsStabilized = value;
            board.SetStabilized(value);
            ball.SetFrozen(value, restoreVelocityOnResume);
            if (value)
            {
                HapticPulser.Pulse(board.PrimaryHand, 0.25f, 0.06f);
                onStabilizeStart?.Invoke();
            }
            else
            {
                onStabilizeEnd?.Invoke();
            }
        }

        void OnControlValueChanged(MiniMapControl control, float value)
        {
            if (Target != null) Target.SetNormalized(control.Channel, value);
        }

        void OnControlReleased(MiniMapControl control)
        {
            if (Target != null) Target.NotifyReleased();
        }

        void UpdateHint()
        {
            if (hintText == null) return;
            string text;
            if (!string.IsNullOrEmpty(OverrideHint)) text = OverrideHint;
            else if (Target == null) text = "";
            else if (!IsStabilized) text = $"{Target.DisplayName} nearby\nRelease one trigger and touch the map,\nor squeeze a GRIP (side button) on a slider / knob";
            else text = Target.IsAligned ? $"{Target.DisplayName}: aligned! Let go to place" : $"Adjust the {Target.DisplayName}";
            if (hintText.text != text) hintText.text = text;
        }
    }
}

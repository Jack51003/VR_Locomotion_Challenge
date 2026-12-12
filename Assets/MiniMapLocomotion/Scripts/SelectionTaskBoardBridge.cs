using UnityEngine;

namespace MiniMapLocomotion
{
    /// <summary>
    /// Makes the course's checkpoint T task (SelectionTaskMeasure: line up a T with a target T, 5 times per
    /// checkpoint) playable with the board, without changing how it is measured or recorded.
    ///
    ///  - At a checkpoint's task panel, A / X starts a round (instead of touching the start button) and
    ///    finishes it (instead of touching the done button). Jumping is off while you're at the task.
    ///  - The spawned T gets an <see cref="InteractableCourseObject"/>, so the board's sliders and knobs move
    ///    and rotate it: bottom slider = left/right, right slider = up/down, top-left knob = turn,
    ///    bottom-left knob = tip forward/back (axes as seen from the task panel).
    ///  - The board only has those 4 controls, so the target T is re-posed to a random pose that those 4
    ///    controls can reach exactly. The error and time are still measured by SelectionTaskMeasure.
    ///  - While a round runs, the board is stabilized (level, ball frozen) automatically.
    ///  - Grabbing the T by hand (MyGrab) still works; the board controls pick up from wherever you leave it.
    /// </summary>
    public class SelectionTaskBoardBridge : MonoBehaviour
    {
        [Header("References (auto-found when empty)")]
        [SerializeField] SelectionTaskMeasure selectionTask;
        [SerializeField] MiniMapBallLocomotion ball;
        [SerializeField] MiniMapInteractionController interaction;

        [Header("Task zone")]
        [Tooltip("The ball must be within this distance (m) of the task panel for A / X to start or finish a round.")]
        [SerializeField, Min(1f)] float taskZoneRadius = 8f;

        [Header("Board control ranges for the T (offsets from where it spawns)")]
        [SerializeField] Vector2 sideRange = new Vector2(-0.45f, 0.45f);
        [SerializeField] Vector2 heightRange = new Vector2(-0.45f, 0.45f);
        [SerializeField] Vector2 turnRange = new Vector2(-180f, 180f);
        [SerializeField] Vector2 tipRange = new Vector2(-90f, 90f);

        [Header("Random target (must stay inside the ranges above)")]
        [SerializeField, Range(0f, 0.45f)] float maxTargetOffset = 0.3f;
        [SerializeField, Range(0f, 0.3f)] float minTargetDistance = 0.12f;
        [SerializeField, Range(0f, 180f)] float maxTargetTurn = 150f;
        [SerializeField, Range(0f, 90f)] float maxTargetTip = 60f;

        [Header("Feedback")]
        [Tooltip("Shows 'aligned' within this distance (m)...")]
        [SerializeField, Min(0f)] float alignedPosition = 0.05f;
        [Tooltip("...and this angle (degrees). Purely a hint: the task records the real error.")]
        [SerializeField, Range(0f, 45f)] float alignedAngle = 8f;

        GameObject configuredT;
        InteractableCourseObject configured;
        bool disabledForHandGrab;

        /// <summary>True while the ball is at a task panel that is waiting, counting down or running.</summary>
        public bool InTaskZone { get; private set; }
        public bool RoundRunning => selectionTask != null && selectionTask.objectT != null;

        void Start()
        {
            if (selectionTask == null) selectionTask = FindAnyObjectByType<SelectionTaskMeasure>();
            if (ball == null) ball = FindAnyObjectByType<MiniMapBallLocomotion>();
            if (interaction == null) interaction = FindAnyObjectByType<MiniMapInteractionController>();
            if (selectionTask == null) { Debug.LogWarning("[MiniMap] No SelectionTaskMeasure in the scene; T task bridge disabled.", this); enabled = false; }
        }

        void Update()
        {
            var sel = selectionTask;
            if (sel == null || ball == null || sel.taskUI == null) return;

            bool near = Vector3.Distance(ball.transform.position, sel.taskUI.transform.position) <= taskZoneRadius;
            bool running = sel.objectT != null;
            bool waiting = sel.taskStartPanel != null && sel.taskStartPanel.activeInHierarchy && !sel.isCountdown && !running;
            InTaskZone = near && (waiting || running || sel.isCountdown);

            if (running && sel.objectT != configuredT) ConfigureRound(sel);
            if (running) HandleHandGrab();

            bool pressed = MiniMapInput.PrimaryButtonDown(HandSide.Left) || MiniMapInput.PrimaryButtonDown(HandSide.Right);
            if (pressed && near)
            {
                if (running)
                {
                    sel.isTaskStart = false;
                    sel.EndOneTask();
                    running = false;
                }
                else if (waiting)
                {
                    sel.isTaskStart = true;
                    sel.StartOneTask();
                    ConfigureRound(sel);
                    running = true;
                }
            }

            ball.JumpBlocked = InTaskZone;
            if (interaction != null)
            {
                bool active = running && configured != null;
                interaction.PreferredTarget = active ? configured : null;
                interaction.ForceStabilize = active;
                interaction.OverrideHint = !InTaskZone ? null
                    : running ? (configured != null && configured.IsAligned
                        ? "Aligned! Press A / X to finish"
                        : "Line up the T with the target\nSliders move it, knobs turn it (grip or trigger)\nA / X = done")
                    : sel.isCountdown ? "Get ready..."
                    : "T task: press A / X to start";
            }
        }

        void ConfigureRound(SelectionTaskMeasure sel)
        {
            configuredT = sel.objectT;
            configured = null;
            disabledForHandGrab = false;
            if (configuredT == null || sel.targetT == null) return;

            // The T prefab has a free (non-kinematic, no gravity) Rigidbody; driven by code it must not drift.
            foreach (var rb in configuredT.GetComponentsInChildren<Rigidbody>())
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.isKinematic = true;
            }

            // Axes as seen by the player: the task panel faces away from the player when the task starts.
            Quaternion frame = sel.taskUI.transform.rotation;

            InteractableCourseObject.SuppressAwakeInit = true;
            var ico = configuredT.GetComponent<InteractableCourseObject>();
            if (ico == null) ico = configuredT.AddComponent<InteractableCourseObject>();
            InteractableCourseObject.SuppressAwakeInit = false;
            ico.ConfigureRuntime("T", taskZoneRadius * 2f, sideRange, heightRange, turnRange, tipRange,
                TiltKnobAxis.PitchX, frame, sel.targetT.transform, alignedPosition, alignedAngle,
                snap: false, ghost: false, kinematicBody: false);

            // Re-pose the target so the 4 board controls can reach it exactly.
            Vector2 offset;
            int guard = 0;
            do
            {
                offset = new Vector2(Random.Range(-maxTargetOffset, maxTargetOffset), Random.Range(-maxTargetOffset, maxTargetOffset));
            } while (offset.magnitude < minTargetDistance && ++guard < 20);
            float turn = Random.Range(-maxTargetTurn, maxTargetTurn);
            float tip = Random.Range(-maxTargetTip, maxTargetTip);
            ico.PoseForOffsets(offset.x, offset.y, turn, tip, out Vector3 pos, out Quaternion rot);
            sel.targetT.transform.SetPositionAndRotation(pos, rot);

            configured = ico;
        }

        // MyGrab parents the T to the hand while it's grabbed; let the hand win, then continue from there.
        void HandleHandGrab()
        {
            if (configured == null) return;
            bool handHolding = configuredT.transform.parent != null;
            if (handHolding && !disabledForHandGrab)
            {
                configured.enabled = false;
                disabledForHandGrab = true;
            }
            else if (!handHolding && disabledForHandGrab)
            {
                configured.Rebase();
                configured.enabled = true;
                disabledForHandGrab = false;
            }
        }

        void OnDisable()
        {
            if (ball != null) ball.JumpBlocked = false;
            if (interaction != null)
            {
                interaction.PreferredTarget = null;
                interaction.ForceStabilize = false;
                interaction.OverrideHint = null;
            }
        }
    }
}

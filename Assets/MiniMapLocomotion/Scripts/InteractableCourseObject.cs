using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace MiniMapLocomotion
{
    /// <summary>The four controls on the board frame.</summary>
    public enum ControlChannel
    {
        /// <summary>Bottom horizontal slider → X position.</summary>
        SliderX = 0,
        /// <summary>Right vertical slider → Y (or Z) position.</summary>
        SliderVertical = 1,
        /// <summary>Top-left knob → yaw (turn around world Y).</summary>
        KnobYaw = 2,
        /// <summary>Bottom-left knob → pitch or roll.</summary>
        KnobTilt = 3,
    }

    public enum VerticalSliderAxis { Y, Z }
    public enum TiltKnobAxis { PitchX, RollZ }

    /// <summary>
    /// Put this on a course object the player can move/rotate with the board controls
    /// (e.g. a T-shaped bridge that has to be turned to cross a gap).
    ///
    /// Ranges are offsets from where the object starts, in world axes. When the ball rolls within
    /// <see cref="interactionRadius"/>, the board's controls bind to this object.
    /// </summary>
    [DisallowMultipleComponent]
    public class InteractableCourseObject : MonoBehaviour
    {
        static readonly List<InteractableCourseObject> all = new List<InteractableCourseObject>();
        /// <summary>Every enabled interactable in the scene.</summary>
        public static IReadOnlyList<InteractableCourseObject> All => all;

        [Header("Proximity")]
        [Tooltip("The ball has to be within this distance (m) for the board controls to bind to this object.")]
        [SerializeField, Min(0.5f)] float interactionRadius = 8f;
        [Tooltip("Name shown on the board while this object is targeted.")]
        [SerializeField] string displayName = "Bridge";

        [Header("Bottom slider → X position (offset from start, m)")]
        [SerializeField] bool enableSliderX = true;
        [SerializeField] Vector2 xRange = new Vector2(-3f, 3f);

        [Header("Right slider → vertical position (offset from start, m)")]
        [SerializeField] bool enableSliderVertical = true;
        [Tooltip("Y = height. Z = forward/back, for objects that should only slide along the ground.")]
        [SerializeField] VerticalSliderAxis verticalAxis = VerticalSliderAxis.Y;
        [SerializeField] Vector2 verticalRange = new Vector2(0f, 3f);

        [Header("Top-left knob → yaw (degrees from start)")]
        [SerializeField] bool enableYaw = true;
        [SerializeField] Vector2 yawRange = new Vector2(-180f, 180f);

        [Header("Bottom-left knob → pitch / roll (degrees from start)")]
        [SerializeField] bool enableTilt = false;
        [SerializeField] TiltKnobAxis tiltAxis = TiltKnobAxis.PitchX;
        [SerializeField] Vector2 tiltRange = new Vector2(-45f, 45f);

        [Header("Motion feel")]
        [Tooltip("How quickly the object follows the controls (higher = snappier). 0 = instantly.")]
        [SerializeField, Range(0f, 40f)] float followSharpness = 18f;
        [Tooltip("Adds a kinematic Rigidbody so the ball rides on the object correctly while it moves.")]
        [SerializeField] bool useKinematicRigidbody = true;

        [Header("Target ghost & alignment")]
        [Tooltip("Where the object should end up. Leave empty for no target. The ghost is drawn here.")]
        [SerializeField] Transform targetPose;
        [Tooltip("See-through material for the ghost (MiniMap/Ghost shader).")]
        [SerializeField] Material ghostMaterial;
        [SerializeField] Color ghostColor = new Color(0.25f, 0.8f, 1f, 0.3f);
        [SerializeField] Color ghostAlignedColor = new Color(0.3f, 1f, 0.4f, 0.45f);
        [Tooltip("Counts as aligned within this distance (m)...")]
        [SerializeField, Min(0f)] float positionTolerance = 0.4f;
        [Tooltip("...and this angle (degrees).")]
        [SerializeField, Range(0f, 45f)] float angleTolerance = 8f;
        [Tooltip("When aligned and the player lets go, snap exactly onto the target.")]
        [SerializeField] bool snapWhenAligned = true;
        [Tooltip("Once snapped, the object can't be moved again.")]
        [SerializeField] bool lockAfterSnap = false;

        [Header("Events")]
        public UnityEvent onAligned;
        public UnityEvent onMisaligned;
        public UnityEvent onSnapped;

        // normalized 0..1 control values, one per channel
        readonly float[] values = new float[4];
        Vector3 startPosition;
        Quaternion startRotation;
        Vector3 goalPosition;
        Quaternion goalRotation;
        Rigidbody body;
        bool aligned;
        bool locked;
        Renderer[] ghostRenderers;
        MaterialPropertyBlock ghostBlock;
        // Axes the X / vertical sliders and the tilt knob work in (world by default; yaw-only).
        Quaternion axisFrame = Quaternion.identity;
        bool showGhost = true;

        /// <summary>Set true right before AddComponent to skip Awake's setup, then call ConfigureRuntime.</summary>
        public static bool SuppressAwakeInit;

        public GameObject GhostInstance { get; private set; }
        public float InteractionRadius => interactionRadius;
        public string DisplayName => displayName;
        public bool IsAligned => aligned;
        public bool IsLocked => locked;

        void Awake()
        {
            if (SuppressAwakeInit) return;
            Initialize();
        }

        void Initialize()
        {
            startPosition = transform.position;
            startRotation = transform.rotation;
            goalPosition = startPosition;
            goalRotation = startRotation;

            // Start values = "no offset" inside each range.
            ResetValues();

            if (useKinematicRigidbody)
            {
                body = GetComponent<Rigidbody>();
                if (body == null) body = gameObject.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.interpolation = RigidbodyInterpolation.Interpolate;
            }

            CreateGhost();
        }

        void OnEnable() { if (!all.Contains(this)) all.Add(this); }
        void OnDisable() { all.Remove(this); }
        void OnDestroy() { if (GhostInstance != null) Destroy(GhostInstance); }

        /// <summary>
        /// Sets the object up from code (e.g. for objects spawned at runtime, like the checkpoint T task).
        /// Add the component with <see cref="SuppressAwakeInit"/> = true, then call this once.
        /// <paramref name="frame"/> = the axes the sliders/tilt knob use (only its heading is used).
        /// </summary>
        public void ConfigureRuntime(string label, float radius, Vector2 x, Vector2 vertical, Vector2 yaw, Vector2 tilt,
            TiltKnobAxis tiltKnobAxis, Quaternion frame, Transform target, float posTolerance, float angTolerance,
            bool snap, bool ghost, bool kinematicBody)
        {
            displayName = label;
            interactionRadius = radius;
            enableSliderX = true; xRange = x;
            enableSliderVertical = true; verticalAxis = VerticalSliderAxis.Y; verticalRange = vertical;
            enableYaw = true; yawRange = yaw;
            enableTilt = true; tiltAxis = tiltKnobAxis; tiltRange = tilt;
            Vector3 f = frame * Vector3.forward; f.y = 0f;
            axisFrame = f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f.normalized, Vector3.up) : Quaternion.identity;
            targetPose = target;
            positionTolerance = posTolerance;
            angleTolerance = angTolerance;
            snapWhenAligned = snap;
            lockAfterSnap = false;
            showGhost = ghost;
            useKinematicRigidbody = kinematicBody;
            Initialize();
        }

        /// <summary>Takes the current pose as the new start (all controls back to "no offset").</summary>
        public void Rebase()
        {
            startPosition = transform.position;
            startRotation = transform.rotation;
            ResetValues();
            RecomputeGoal();
        }

        /// <summary>Pose the object reaches with the given control offsets (m, m, degrees, degrees), in this object's axes.</summary>
        public void PoseForOffsets(float x, float vertical, float yaw, float tilt, out Vector3 position, out Quaternion rotation)
        {
            Vector3 offset = new Vector3(x, verticalAxis == VerticalSliderAxis.Y ? vertical : 0f, verticalAxis == VerticalSliderAxis.Z ? vertical : 0f);
            position = startPosition + axisFrame * offset;
            Vector3 tiltAxisWorld = axisFrame * (tiltAxis == TiltKnobAxis.PitchX ? Vector3.right : Vector3.forward);
            rotation = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(tilt, tiltAxisWorld) * startRotation;
        }

        public bool IsChannelEnabled(ControlChannel c)
        {
            if (locked) return false;
            switch (c)
            {
                case ControlChannel.SliderX: return enableSliderX;
                case ControlChannel.SliderVertical: return enableSliderVertical;
                case ControlChannel.KnobYaw: return enableYaw;
                default: return enableTilt;
            }
        }

        /// <summary>Current control value (0..1) for a channel, so the board controls can start where the object is.</summary>
        public float GetNormalized(ControlChannel c) => values[(int)c];

        /// <summary>Set a control value (0..1). Called by the board controls.</summary>
        public void SetNormalized(ControlChannel c, float value)
        {
            if (!IsChannelEnabled(c)) return;
            values[(int)c] = Mathf.Clamp01(value);
            RecomputeGoal();
        }

        void RecomputeGoal()
        {
            float x = enableSliderX ? Mathf.Lerp(xRange.x, xRange.y, values[0]) : 0f;
            float v = enableSliderVertical ? Mathf.Lerp(verticalRange.x, verticalRange.y, values[1]) : 0f;
            float yaw = enableYaw ? Mathf.Lerp(yawRange.x, yawRange.y, values[2]) : 0f;
            float tilt = enableTilt ? Mathf.Lerp(tiltRange.x, tiltRange.y, values[3]) : 0f;

            // Yaw around world up, then tilt, applied on top of the starting rotation.
            PoseForOffsets(x, v, yaw, tilt, out goalPosition, out goalRotation);
        }

        void FixedUpdate()
        {
            if (body == null) return;
            float k = followSharpness <= 0f ? 1f : 1f - Mathf.Exp(-followSharpness * Time.fixedDeltaTime);
            body.MovePosition(Vector3.Lerp(body.position, goalPosition, k));
            body.MoveRotation(Quaternion.Slerp(body.rotation, goalRotation, k));
        }

        void Update()
        {
            if (body == null)
            {
                float k = followSharpness <= 0f ? 1f : 1f - Mathf.Exp(-followSharpness * Time.deltaTime);
                transform.SetPositionAndRotation(
                    Vector3.Lerp(transform.position, goalPosition, k),
                    Quaternion.Slerp(transform.rotation, goalRotation, k));
            }
            UpdateAlignment();
        }

        void UpdateAlignment()
        {
            if (targetPose == null) return;
            bool now = Vector3.Distance(goalPosition, targetPose.position) <= positionTolerance &&
                       Quaternion.Angle(goalRotation, targetPose.rotation) <= angleTolerance;
            if (now != aligned)
            {
                aligned = now;
                SetGhostColor(aligned ? ghostAlignedColor : ghostColor);
                if (aligned) onAligned?.Invoke(); else onMisaligned?.Invoke();
            }
        }

        /// <summary>Called when the player lets go of a control. Snaps onto the target if close enough.</summary>
        public void NotifyReleased()
        {
            if (!snapWhenAligned || !aligned || targetPose == null || locked) return;
            goalPosition = targetPose.position;
            goalRotation = targetPose.rotation;
            if (lockAfterSnap)
            {
                locked = true;
                if (GhostInstance != null) GhostInstance.SetActive(false);
            }
            onSnapped?.Invoke();
        }

        /// <summary>Puts the object back where it started.</summary>
        public void ResetToStart()
        {
            locked = false;
            ResetValues();
            RecomputeGoal();
            if (GhostInstance != null && targetPose != null) GhostInstance.SetActive(true);
        }

        void ResetValues()
        {
            values[0] = InverseLerpUnclamped(xRange, 0f);
            values[1] = InverseLerpUnclamped(verticalRange, 0f);
            values[2] = InverseLerpUnclamped(yawRange, 0f);
            values[3] = InverseLerpUnclamped(tiltRange, 0f);
        }

        // ------------------------------------------------------------------ ghost

        void CreateGhost()
        {
            if (targetPose == null || !showGhost) return;
            GhostInstance = new GameObject(name + " (Ghost)");
            GhostInstance.AddComponent<MiniMapExclude>(); // the replica adds its own copy explicitly
            var gt = GhostInstance.transform;
            gt.SetPositionAndRotation(targetPose.position, targetPose.rotation);
            gt.localScale = transform.lossyScale;

            var list = new List<Renderer>();
            foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var go = new GameObject(r.name + " ghost");
                var t = go.transform;
                t.SetParent(gt, false);
                t.localPosition = transform.InverseTransformPoint(r.transform.position);
                t.localRotation = Quaternion.Inverse(transform.rotation) * r.transform.rotation;
                Vector3 rs = r.transform.lossyScale, ps = transform.lossyScale;
                t.localScale = new Vector3(rs.x / ps.x, rs.y / ps.y, rs.z / ps.z);
                go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var mr = go.AddComponent<MeshRenderer>();
                var mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = ghostMaterial;
                mr.sharedMaterials = mats;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                list.Add(mr);
            }
            ghostRenderers = list.ToArray();
            ghostBlock = new MaterialPropertyBlock();
            SetGhostColor(ghostColor);
            if (ghostMaterial == null)
                Debug.LogWarning($"[MiniMap] {name}: no ghost material assigned, the ghost will be invisible/pink.", this);
        }

        void SetGhostColor(Color c)
        {
            if (ghostRenderers == null) return;
            ghostBlock.SetColor("_Color", c);
            foreach (var r in ghostRenderers) if (r != null) r.SetPropertyBlock(ghostBlock);
        }

        static float InverseLerpUnclamped(Vector2 range, float value) =>
            Mathf.Approximately(range.x, range.y) ? 0f : Mathf.Clamp01((value - range.x) / (range.y - range.x));

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.6f);
            Gizmos.DrawWireSphere(transform.position, interactionRadius);
            if (targetPose != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(transform.position, targetPose.position);
            }
        }
    }
}

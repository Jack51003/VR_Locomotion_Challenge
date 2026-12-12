using UnityEngine;
using UnityEngine.Events;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace MiniMapLocomotion
{
    /// <summary>
    /// The player's "body": a full-size physics ball that rolls on the REAL course colliders.
    /// The mini-map ball is only a picture of this one, so slopes, gaps, collisions and falls
    /// always match the real course exactly (and physics stays stable — a millimetre-sized ball
    /// on a 1:40 replica would tunnel through geometry).
    ///
    /// Tilt input comes from <see cref="MiniMapBoardController"/>; the camera rig follows this ball
    /// through <see cref="PlayerWorldSynchronizer"/>.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
    public class MiniMapBallLocomotion : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] MiniMapBoardController board;

        [Header("Rolling")]
        [Tooltip("Acceleration (m/s²) at full tilt while on the ground.")]
        [SerializeField, Range(1f, 60f)] float acceleration = 16f;
        [Tooltip("Top speed (m/s) the tilt can push you to. Gravity on slopes can still take you faster.")]
        [SerializeField, Range(1f, 40f)] float maxRollSpeed = 12f;
        [Tooltip("Extra push (multiplier) when tilting against your current motion, for snappy turnarounds.")]
        [SerializeField, Range(1f, 4f)] float reverseBoost = 1.8f;
        [Tooltip("How much control you keep in the air (0 = none, 1 = full).")]
        [SerializeField, Range(0f, 1f)] float airControl = 0.35f;

        [Header("Braking / damping")]
        [Tooltip("Deceleration (m/s²) when the board is level (in the deadzone) and you're on the ground.")]
        [SerializeField, Range(0f, 30f)] float idleBraking = 4f;
        [Tooltip("Deceleration (m/s²) while holding the brake button (default: either grip).")]
        [SerializeField, Range(0f, 60f)] float brakeDeceleration = 22f;
        [Tooltip("Button that brakes, on either controller. Grip by default, because the index triggers hold the board.")]
        [SerializeField] GrabButton brakeButton = GrabButton.Grip;
        [Tooltip("Button value that counts as braking. High, so resting your fingers on the grip doesn't brake.")]
        [SerializeField, Range(0.1f, 1f)] float brakeButtonThreshold = 0.8f;
        [Tooltip("Rigidbody angular damping. Higher = ball stops spinning sooner.")]
        [SerializeField, Range(0f, 5f)] float angularDamping = 0.6f;
        [Tooltip("Surface grip. Higher = rolls instead of sliding, turns tighter on slopes.")]
        [SerializeField, Range(0f, 1.5f)] float friction = 0.6f;
        [Tooltip("Bounciness when landing / hitting walls. 0 = no bounce (most precise).")]
        [SerializeField, Range(0f, 1f)] float bounciness = 0f;

        [Header("Jump (A / X on the board hand, Space in the editor)")]
        [SerializeField] bool enableJump = true;
        [Tooltip("Upward velocity change (m/s) on jump. ~5 clears 1.3 m, ~7 clears 2.5 m.")]
        [SerializeField, Range(0f, 20f)] float jumpImpulse = 6f;
        [Tooltip("You can still jump this long (s) after rolling off an edge.")]
        [SerializeField, Range(0f, 0.3f)] float coyoteTime = 0.12f;
        [Tooltip("A jump pressed this long (s) before landing still happens on landing.")]
        [SerializeField, Range(0f, 0.3f)] float jumpBuffer = 0.12f;

        [Header("Ground check")]
        [Tooltip("Layers the ball counts as ground (the real course).")]
        [SerializeField] LayerMask groundLayers = ~0;
        [Tooltip("Extra distance (m) below the ball that still counts as grounded.")]
        [SerializeField, Range(0.01f, 0.5f)] float groundCheckDistance = 0.12f;
        [Tooltip("Surfaces steeper than this (degrees) are walls, not ground.")]
        [SerializeField, Range(10f, 80f)] float maxGroundAngle = 55f;

        [Header("Events")]
        public UnityEvent onJump;
        public UnityEvent onLanded;

        // ---- state ----
        public Rigidbody Body { get; private set; }
        public float Radius => sphere != null ? sphere.radius * MaxAbsScale() : 0.5f;
        public bool IsGrounded { get; private set; }
        public Vector3 GroundNormal { get; private set; } = Vector3.up;
        /// <summary>Seconds since the ball last touched ground.</summary>
        public float AirTime { get; private set; }
        public bool IsFrozen { get; private set; }
        /// <summary>When true, A / X don't jump (they're used by something else, e.g. the checkpoint T task).</summary>
        public bool JumpBlocked { get; set; }
        public Vector3 Velocity => Body != null ? Body.linearVelocity : Vector3.zero;

        SphereCollider sphere;
        float lastGroundedTime = -10f;
        float jumpPressedTime = -10f;
        bool wasGrounded;
        bool frozenWasKinematic;
        Vector3 frozenVelocity;
        float externalTiltScale = 1f;

        void Awake()
        {
            Body = GetComponent<Rigidbody>();
            sphere = GetComponent<SphereCollider>();
            Body.useGravity = true;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            Body.angularDamping = angularDamping;
            Body.maxAngularVelocity = 50f;

            if (sphere.sharedMaterial == null)
            {
                sphere.sharedMaterial = new PhysicsMaterial("PlayerBall (runtime)")
                {
                    dynamicFriction = friction,
                    staticFriction = friction,
                    bounciness = bounciness,
                    frictionCombine = PhysicsMaterialCombine.Average,
                    bounceCombine = PhysicsMaterialCombine.Minimum,
                };
            }
        }

        void Update()
        {
            // Read buttons in Update (FixedUpdate can miss single-frame presses).
            bool jumpPressed = !JumpBlocked && (MiniMapInput.PrimaryButtonDown(HandSide.Left) || MiniMapInput.PrimaryButtonDown(HandSide.Right));
#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) jumpPressed = true;
#endif
            if (jumpPressed) jumpPressedTime = Time.time;
        }

        void FixedUpdate()
        {
            if (IsFrozen) return;
            UpdateGrounded();

            Vector3 tilt = board != null ? board.TiltWorld * externalTiltScale : Vector3.zero;
            Vector3 v = Body.linearVelocity;
            Vector3 horizontal = new Vector3(v.x, 0f, v.z);
            float control = IsGrounded ? 1f : airControl;

            // --- tilt acceleration ---
            if (tilt.sqrMagnitude > 1e-6f)
            {
                Vector3 dir = tilt;
                // On slopes, push along the surface so you don't fight the ground.
                if (IsGrounded) dir = Vector3.ProjectOnPlane(dir, GroundNormal);
                float along = Vector3.Dot(horizontal, tilt.normalized);
                float boost = along < 0f ? reverseBoost : 1f;
                // Stop adding speed in a direction once you're at max roll speed in that direction.
                float speedFactor = along >= maxRollSpeed ? 0f : 1f;
                Body.AddForce(dir * (acceleration * control * boost * speedFactor), ForceMode.Acceleration);
            }
            else if (IsGrounded && idleBraking > 0f)
            {
                ApplyBraking(horizontal, idleBraking);
            }

            // --- active brake ---
            if (IsGrounded &&
                Mathf.Max(MiniMapInput.GrabValue(HandSide.Left, brakeButton), MiniMapInput.GrabValue(HandSide.Right, brakeButton)) >= brakeButtonThreshold)
            {
                ApplyBraking(horizontal, brakeDeceleration);
            }

            // --- jump (with coyote time + input buffer) ---
            bool canJump = enableJump && Time.time - lastGroundedTime <= coyoteTime;
            if (canJump && Time.time - jumpPressedTime <= jumpBuffer)
            {
                jumpPressedTime = -10f;
                lastGroundedTime = -10f;
                Vector3 vel = Body.linearVelocity;
                if (vel.y < 0f) vel.y = 0f;
                Body.linearVelocity = vel + Vector3.up * jumpImpulse;
                onJump?.Invoke();
            }
        }

        void ApplyBraking(Vector3 horizontal, float decel)
        {
            float speed = horizontal.magnitude;
            if (speed < 1e-3f) return;
            float dv = Mathf.Min(speed, decel * Time.fixedDeltaTime);
            Body.AddForce(-horizontal / speed * dv, ForceMode.VelocityChange);
        }

        void UpdateGrounded()
        {
            float r = Radius;
            bool grounded = false;
            Vector3 normal = Vector3.up;
            // Cast a slightly smaller sphere down so we detect ground under the ball, not walls beside it.
            if (Physics.SphereCast(Body.position, r * 0.9f, Vector3.down, out RaycastHit hit,
                    r * 0.1f + groundCheckDistance, groundLayers, QueryTriggerInteraction.Ignore))
            {
                if (Vector3.Angle(hit.normal, Vector3.up) <= maxGroundAngle && hit.rigidbody != Body)
                {
                    grounded = true;
                    normal = hit.normal;
                }
            }

            IsGrounded = grounded;
            GroundNormal = normal;
            if (grounded)
            {
                lastGroundedTime = Time.time;
                if (!wasGrounded && AirTime > 0.15f) onLanded?.Invoke();
                AirTime = 0f;
            }
            else
            {
                AirTime += Time.fixedDeltaTime;
            }
            wasGrounded = grounded;
        }

        /// <summary>Freezes the ball in place (used while manipulating an object).</summary>
        public void SetFrozen(bool frozen, bool restoreVelocity = false)
        {
            if (IsFrozen == frozen) return;
            IsFrozen = frozen;
            if (frozen)
            {
                frozenVelocity = Body.linearVelocity;
                frozenWasKinematic = Body.isKinematic;
                Body.linearVelocity = Vector3.zero;
                Body.angularVelocity = Vector3.zero;
                Body.isKinematic = true;
            }
            else
            {
                Body.isKinematic = frozenWasKinematic;
                if (!Body.isKinematic)
                {
                    Body.linearVelocity = restoreVelocity ? frozenVelocity : Vector3.zero;
                    Body.angularVelocity = Vector3.zero;
                }
            }
        }

        /// <summary>Instantly moves the ball (respawn). <paramref name="groundPoint"/> is where its bottom should touch.</summary>
        public void TeleportTo(Vector3 groundPoint)
        {
            Vector3 p = groundPoint + Vector3.up * (Radius + 0.02f);
            bool wasKinematic = Body.isKinematic;
            Body.isKinematic = true;
            Body.position = p;
            transform.position = p;
            Body.isKinematic = wasKinematic;
            if (!Body.isKinematic)
            {
                Body.linearVelocity = Vector3.zero;
                Body.angularVelocity = Vector3.zero;
            }
            AirTime = 0f;
            Physics.SyncTransforms();
        }

        /// <summary>Adds an instant velocity change (boost pads, bumpers).</summary>
        public void AddImpulse(Vector3 velocityChange)
        {
            if (IsFrozen) return;
            Body.AddForce(velocityChange, ForceMode.VelocityChange);
        }

        /// <summary>Scales tilt input from code (e.g. slow-mo zones). 1 = normal.</summary>
        public void SetTiltScale(float scale) => externalTiltScale = Mathf.Max(0f, scale);

        float MaxAbsScale()
        {
            Vector3 s = transform.lossyScale;
            return Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }

        void OnValidate()
        {
            if (Body == null) Body = GetComponent<Rigidbody>();
            if (Body != null) Body.angularDamping = angularDamping;
        }
    }
}

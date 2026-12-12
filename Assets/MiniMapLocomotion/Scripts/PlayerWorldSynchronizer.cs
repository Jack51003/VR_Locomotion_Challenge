using UnityEngine;
using UnityEngine.Events;

namespace MiniMapLocomotion
{
    /// <summary>
    /// Keeps the VR player standing on the physics ball: every frame the camera rig root is moved
    /// so your feet are at the bottom of the ball. Only position changes, never rotation, so your
    /// horizon always stays level (the main thing that keeps this comfortable).
    ///
    /// Also handles falling off the course: below a kill height, or airborne for too long,
    /// you respawn at the current checkpoint (ParkourCounter's respawn point if it is running).
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class PlayerWorldSynchronizer : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("The rig root that moves through the world: the object with LocomotionTechnique (OVRCameraRigInteraction root).")]
        [SerializeField] Transform playerRig;
        [SerializeField] MiniMapBallLocomotion ball;
        [Tooltip("Optional. If set, its currentRespawnPos is used as the checkpoint once the parkour has started.")]
        [SerializeField] ParkourCounter parkourCounter;
        [Tooltip("Optional. Gets told about falls/respawns.")]
        [SerializeField] SpeedrunCourseManager courseManager;

        [Header("Following")]
        [Tooltip("Extra height (m) added to the rig. Use ~0.5–0.8 if you play seated.")]
        [SerializeField] float eyeHeightOffset = 0f;
        [Tooltip("0 = rig sticks exactly to the ball (best for precision). Higher values smooth vertical bumps only.")]
        [SerializeField, Range(0f, 0.3f)] float verticalSmoothing = 0.06f;
        [Tooltip("Place the ball under the rig's current position when the game starts.")]
        [SerializeField] bool snapBallToRigOnStart = true;

        [Header("Pickup trigger (coins, banners)")]
        [Tooltip("The rig's trigger capsule (on LocomotionTechnique) is centred on the rig origin, i.e. your feet, so it only reaches 0.85 m up. " +
                 "With this on it is stretched from the feet to above the head so coins at chest/head height register.")]
        [SerializeField] bool fitRigTriggerToBody = true;
        [Tooltip("Height (m) of the pickup capsule, measured from the feet.")]
        [SerializeField, Range(0.5f, 3f)] float bodyTriggerHeight = 2.1f;
        [Tooltip("Radius (m) of the pickup capsule. Bigger = more forgiving coin pickups.")]
        [SerializeField, Range(0.1f, 1.5f)] float bodyTriggerRadius = 0.6f;

        [Header("Falling & respawn")]
        [Tooltip("Falling below this world height counts as falling off the course.")]
        [SerializeField] float killHeight = -15f;
        [Tooltip("Airborne longer than this (s) counts as falling off. 0 = disabled. Make it longer than your biggest intended jump.")]
        [SerializeField, Range(0f, 10f)] float maxAirTime = 3.5f;
        [Tooltip("Respawn point used before the parkour starts / when no ParkourCounter is assigned. Defaults to the start position.")]
        [SerializeField] Transform defaultRespawnPoint;
        [Tooltip("Haptic buzz on both hands when you respawn.")]
        [SerializeField, Range(0f, 1f)] float respawnHaptic = 0.6f;

        [Header("Events")]
        public UnityEvent onFell;
        public UnityEvent onRespawned;

        Vector3 startPosition;
        Vector3 checkpointPosition;
        bool hasCheckpoint;
        float smoothedY;
        float smoothYVel;
        bool initialized;

        public MiniMapBallLocomotion Ball => ball;
        public int FallCount { get; private set; }

        void Start()
        {
            if (playerRig == null)
            {
                var loco = FindAnyObjectByType<LocomotionTechnique>();
                if (loco != null) playerRig = loco.transform;
            }
            if (ball == null || playerRig == null)
            {
                Debug.LogError("[MiniMap] PlayerWorldSynchronizer needs a ball and a player rig.", this);
                enabled = false;
                return;
            }

            if (snapBallToRigOnStart) ball.TeleportTo(playerRig.position);
            startPosition = defaultRespawnPoint != null ? defaultRespawnPoint.position : playerRig.position;
            IgnoreRigCollisions();
            if (fitRigTriggerToBody) FitPickupTrigger();
            smoothedY = FeetPosition().y;
            initialized = true;
        }

        /// <summary>The ball must never bump into the player's own colliders (head, hands, trigger capsule).</summary>
        void IgnoreRigCollisions()
        {
            var ballCol = ball.GetComponent<Collider>();
            foreach (var c in playerRig.GetComponentsInChildren<Collider>(true))
                Physics.IgnoreCollision(ballCol, c, true);
        }

        /// <summary>Stretches the rig's trigger capsule over the whole body (feet → above head).</summary>
        void FitPickupTrigger()
        {
            var capsule = playerRig.GetComponent<CapsuleCollider>();
            if (capsule == null || !capsule.isTrigger)
            {
                Debug.LogWarning("[MiniMap] No trigger CapsuleCollider on the player rig; coin/banner pickups depend on it.", playerRig);
                return;
            }
            capsule.direction = 1; // Y axis
            capsule.radius = bodyTriggerRadius;
            capsule.height = Mathf.Max(bodyTriggerHeight, bodyTriggerRadius * 2f);
            // The rig origin is at the feet (minus the seated eye-height offset).
            capsule.center = new Vector3(0f, bodyTriggerHeight * 0.5f - eyeHeightOffset, 0f);
            Debug.Log($"[MiniMap] Pickup trigger fitted to body: height {capsule.height:0.00} m, radius {capsule.radius:0.00} m.", playerRig);
        }

        Vector3 FeetPosition()
        {
            // Rigidbody interpolation makes transform.position smooth between physics steps.
            return ball.transform.position + Vector3.down * ball.Radius;
        }

        void LateUpdate()
        {
            if (!initialized) return;

            Vector3 feet = FeetPosition();
            smoothedY = verticalSmoothing > 0f
                ? Mathf.SmoothDamp(smoothedY, feet.y, ref smoothYVel, verticalSmoothing)
                : feet.y;
            // Never let smoothing lag far behind (big drops / respawns).
            if (Mathf.Abs(smoothedY - feet.y) > 1.5f) smoothedY = feet.y;

            playerRig.position = new Vector3(feet.x, smoothedY + eyeHeightOffset, feet.z);

            if (!ball.IsFrozen && (feet.y < killHeight || (maxAirTime > 0f && ball.AirTime > maxAirTime)))
            {
                FallCount++;
                onFell?.Invoke();
                if (courseManager != null) courseManager.RegisterFall();
                Respawn();
            }
        }

        /// <summary>Respawn at the current checkpoint.</summary>
        public void Respawn() => RespawnAt(CurrentRespawnPoint());

        /// <summary>Respawn at a specific point (the point is where your feet go).</summary>
        public void RespawnAt(Vector3 point)
        {
            ball.TeleportTo(point);
            smoothedY = point.y;
            smoothYVel = 0f;
            playerRig.position = point + Vector3.up * eyeHeightOffset;
            if (respawnHaptic > 0f)
            {
                HapticPulser.Pulse(HandSide.Left, respawnHaptic, 0.15f);
                HapticPulser.Pulse(HandSide.Right, respawnHaptic, 0.15f);
            }
            onRespawned?.Invoke();
        }

        /// <summary>Called by CourseTrigger checkpoints for courses that don't use ParkourCounter.</summary>
        public void SetCheckpoint(Vector3 point)
        {
            checkpointPosition = point;
            hasCheckpoint = true;
        }

        public Vector3 CurrentRespawnPoint()
        {
            if (parkourCounter != null && parkourCounter.parkourStart) return parkourCounter.currentRespawnPos;
            if (hasCheckpoint) return checkpointPosition;
            return startPosition;
        }
    }
}

using UnityEngine;
using UnityEngine.Events;

namespace MiniMapLocomotion
{
    public enum CourseTriggerType { Start, Checkpoint, Finish, Coin, KillZone, BoostPad }

    /// <summary>
    /// Drop-in trigger volume for new course pieces you build. Needs a Collider with "Is Trigger" on.
    /// Reacts to the player's physics ball.
    ///
    ///  Start / Checkpoint / Finish → SpeedrunCourseManager (and Checkpoint sets the respawn point)
    ///  Coin      → counts a coin and hides itself
    ///  KillZone  → instant respawn (water, lava, out of bounds)
    ///  BoostPad  → launches the ball along this object's forward (blue arrow) direction
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class CourseTrigger : MonoBehaviour
    {
        [SerializeField] CourseTriggerType type = CourseTriggerType.Checkpoint;

        [Header("Checkpoint")]
        [Tooltip("Where you respawn after passing this checkpoint. Empty = this object's position.")]
        [SerializeField] Transform respawnPoint;

        [Header("Boost pad")]
        [Tooltip("Velocity added (m/s) along this object's forward axis. Tilt the object up for a launch ramp.")]
        [SerializeField, Range(0f, 60f)] float boostSpeed = 14f;
        [Tooltip("Seconds before the pad can fire again.")]
        [SerializeField, Range(0f, 5f)] float boostCooldown = 0.5f;

        [Header("Coin")]
        [Tooltip("Optional sound played when collected.")]
        [SerializeField] AudioSource collectSound;

        [Header("References (auto-found if empty)")]
        [SerializeField] SpeedrunCourseManager courseManager;
        [SerializeField] PlayerWorldSynchronizer synchronizer;

        [Header("Events")]
        public UnityEvent onTriggered;

        float lastBoostTime = -10f;

        void Reset()
        {
            var c = GetComponent<Collider>();
            if (c != null) c.isTrigger = true;
        }

        void Start()
        {
            if (courseManager == null) courseManager = FindAnyObjectByType<SpeedrunCourseManager>();
            if (synchronizer == null) synchronizer = FindAnyObjectByType<PlayerWorldSynchronizer>();
        }

        void OnTriggerEnter(Collider other)
        {
            var ball = other.attachedRigidbody != null ? other.attachedRigidbody.GetComponent<MiniMapBallLocomotion>() : null;
            if (ball == null) return;

            switch (type)
            {
                case CourseTriggerType.Start:
                    if (courseManager != null) courseManager.StartRun();
                    SetCheckpoint();
                    break;
                case CourseTriggerType.Checkpoint:
                    if (courseManager != null) courseManager.Checkpoint();
                    SetCheckpoint();
                    break;
                case CourseTriggerType.Finish:
                    if (courseManager != null) courseManager.FinishRun();
                    break;
                case CourseTriggerType.Coin:
                    if (courseManager != null) courseManager.RegisterCoin();
                    if (collectSound != null) collectSound.Play();
                    gameObject.SetActive(false);
                    break;
                case CourseTriggerType.KillZone:
                    if (synchronizer != null) synchronizer.Respawn();
                    if (courseManager != null) courseManager.RegisterFall();
                    break;
                case CourseTriggerType.BoostPad:
                    if (Time.time - lastBoostTime < boostCooldown) return;
                    lastBoostTime = Time.time;
                    ball.AddImpulse(transform.forward * boostSpeed);
                    HapticPulser.Pulse(HandSide.Left, 0.5f, 0.08f);
                    HapticPulser.Pulse(HandSide.Right, 0.5f, 0.08f);
                    break;
            }
            onTriggered?.Invoke();
        }

        void SetCheckpoint()
        {
            if (synchronizer != null)
                synchronizer.SetCheckpoint(respawnPoint != null ? respawnPoint.position : transform.position);
        }

        void OnDrawGizmos()
        {
            Gizmos.color = type switch
            {
                CourseTriggerType.Start => Color.green,
                CourseTriggerType.Finish => Color.magenta,
                CourseTriggerType.KillZone => Color.red,
                CourseTriggerType.BoostPad => Color.cyan,
                CourseTriggerType.Coin => Color.yellow,
                _ => Color.white,
            };
            Gizmos.DrawWireSphere(transform.position, 0.3f);
            if (type == CourseTriggerType.BoostPad) Gizmos.DrawRay(transform.position, transform.forward * 2f);
        }
    }
}

using UnityEngine;

namespace MiniMapLocomotion
{
    /// <summary>
    /// A slider on the board frame. The handle moves along this object's local
    /// <see cref="slideAxis"/>, centered on this object, over <see cref="trackLength"/> meters.
    /// Grab the handle with the free hand and slide it; the value is 0 at one end, 1 at the other.
    /// </summary>
    public class MiniMapSliderControl : MiniMapControl
    {
        [Header("Slider")]
        [Tooltip("The moving handle (usually the same object as Grab Point).")]
        [SerializeField] Transform handle;
        [Tooltip("Direction the handle travels, in this object's local space.")]
        [SerializeField] Vector3 slideAxis = Vector3.right;
        [Tooltip("Total travel of the handle (m).")]
        [SerializeField, Range(0.02f, 0.5f)] float trackLength = 0.22f;
        [Tooltip("Hand movement multiplier. >1 = less arm movement for the full range.")]
        [SerializeField, Range(0.25f, 4f)] float handGain = 1f;
        [Tooltip("A haptic tick every this much value change (0.1 = ten ticks over the track).")]
        [SerializeField, Range(0.01f, 0.5f)] float tickStep = 0.1f;

        float grabStartValue;
        float grabStartProjection;

        protected override void Start()
        {
            if (handle == null) handle = grabPoint;
            base.Start();
        }

        float ProjectHand()
        {
            Vector3 local = transform.InverseTransformPoint(handAnchor.position);
            return Vector3.Dot(local, slideAxis.normalized);
        }

        protected override void OnGrabStarted()
        {
            // Relative grabbing: the handle doesn't jump to the hand, it moves with it from here.
            grabStartValue = Value;
            grabStartProjection = ProjectHand();
        }

        protected override float ComputeGrabbedValue()
        {
            float delta = (ProjectHand() - grabStartProjection) * handGain;
            return grabStartValue + delta / Mathf.Max(0.001f, trackLength);
        }

        protected override void ApplyVisual(float value)
        {
            if (handle == null) return;
            // Keep the handle's offset across the track (e.g. its height) and only move it along the axis.
            Vector3 axis = slideAxis.normalized;
            Vector3 across = handle.localPosition - Vector3.Project(handle.localPosition, axis);
            handle.localPosition = across + axis * Mathf.Lerp(-trackLength * 0.5f, trackLength * 0.5f, value);
        }

        protected override bool ShouldTick(float oldValue, float newValue) =>
            Mathf.FloorToInt(oldValue / tickStep) != Mathf.FloorToInt(newValue / tickStep);

        protected override void OnDrawGizmosSelected()
        {
            base.OnDrawGizmosSelected();
            Gizmos.color = Color.yellow;
            Vector3 a = transform.TransformPoint(-slideAxis.normalized * trackLength * 0.5f);
            Vector3 b = transform.TransformPoint(slideAxis.normalized * trackLength * 0.5f);
            Gizmos.DrawLine(a, b);
        }
    }
}

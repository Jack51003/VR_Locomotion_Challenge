using UnityEngine;

namespace MiniMapLocomotion
{
    public enum KnobGrabStyle
    {
        /// <summary>Grab and twist your wrist, like a stove knob.</summary>
        WristTwist,
        /// <summary>Grab and move your hand in a circle around the knob, like a crank.</summary>
        OrbitAroundKnob,
    }

    /// <summary>
    /// A rotary knob on the board frame. Rotates around this object's local <see cref="rotationAxis"/>
    /// between <see cref="minAngle"/> and <see cref="maxAngle"/>; value 0 = min, 1 = max.
    /// </summary>
    public class MiniMapKnobControl : MiniMapControl
    {
        [Header("Knob")]
        [Tooltip("The part that visually turns (knob cap).")]
        [SerializeField] Transform knobVisual;
        [Tooltip("Axis the knob turns around, in this object's local space (up = out of the board).")]
        [SerializeField] Vector3 rotationAxis = Vector3.up;
        [SerializeField] KnobGrabStyle grabStyle = KnobGrabStyle.WristTwist;
        [Tooltip("Knob angle (degrees) at value 0.")]
        [SerializeField] float minAngle = -150f;
        [Tooltip("Knob angle (degrees) at value 1.")]
        [SerializeField] float maxAngle = 150f;
        [Tooltip("Degrees the knob turns per degree your hand turns. >1 = less wrist twisting for the full range.")]
        [SerializeField, Range(0.25f, 5f)] float handGain = 1.5f;
        [Tooltip("A haptic tick every this many knob degrees.")]
        [SerializeField, Range(1f, 90f)] float detentDegrees = 15f;

        Quaternion visualBaseRotation;
        float knobAngle;
        Vector3 lastHandVector;

        protected override void Start()
        {
            if (knobVisual == null) knobVisual = grabPoint;
            if (knobVisual != null) visualBaseRotation = knobVisual.localRotation;
            base.Start();
        }

        Vector3 WorldAxis => transform.TransformDirection(rotationAxis.normalized);

        Vector3 HandVector()
        {
            Vector3 axis = WorldAxis;
            if (grabStyle == KnobGrabStyle.OrbitAroundKnob)
                return Vector3.ProjectOnPlane(handAnchor.position - grabPoint.position, axis);

            // Wrist twist: the controller's forward direction projected onto the knob's plane;
            // fall back to its right vector when pointing along the axis.
            Vector3 v = Vector3.ProjectOnPlane(handAnchor.forward, axis);
            if (v.sqrMagnitude < 0.05f) v = Vector3.ProjectOnPlane(handAnchor.right, axis);
            return v;
        }

        protected override void OnGrabStarted()
        {
            knobAngle = Mathf.Lerp(minAngle, maxAngle, Value);
            lastHandVector = HandVector();
        }

        protected override float ComputeGrabbedValue()
        {
            Vector3 v = HandVector();
            if (v.sqrMagnitude > 1e-6f && lastHandVector.sqrMagnitude > 1e-6f)
            {
                float delta = Vector3.SignedAngle(lastHandVector, v, WorldAxis);
                knobAngle = Mathf.Clamp(knobAngle + delta * handGain, Mathf.Min(minAngle, maxAngle), Mathf.Max(minAngle, maxAngle));
            }
            lastHandVector = v;
            return Mathf.InverseLerp(minAngle, maxAngle, knobAngle);
        }

        protected override void ApplyVisual(float value)
        {
            if (knobVisual == null) return;
            float angle = Mathf.Lerp(minAngle, maxAngle, value);
            knobVisual.localRotation = Quaternion.AngleAxis(angle, rotationAxis.normalized) * visualBaseRotation;
        }

        protected override bool ShouldTick(float oldValue, float newValue)
        {
            float a = Mathf.Lerp(minAngle, maxAngle, oldValue);
            float b = Mathf.Lerp(minAngle, maxAngle, newValue);
            return Mathf.FloorToInt(a / detentDegrees) != Mathf.FloorToInt(b / detentDegrees);
        }
    }
}

using System;
using UnityEngine;
using UnityEngine.Events;

namespace MiniMapLocomotion
{
    /// <summary>
    /// Shared behaviour for the sliders and knobs on the board frame: grabbing with the free hand,
    /// hover/grab highlight, haptic ticks and a 0..1 value. Subclasses only decide how the hand
    /// movement turns into a value and how the control looks.
    /// </summary>
    public abstract class MiniMapControl : MonoBehaviour
    {
        [Header("Binding")]
        [Tooltip("Which property of the targeted course object this control changes.")]
        [SerializeField] protected ControlChannel channel;

        [Header("Grabbing")]
        [Tooltip("The part the hand grabs (handle / knob cap). Distance is measured to this.")]
        [SerializeField] protected Transform grabPoint;
        [Tooltip("How close (m) the free controller has to be to grab.")]
        [SerializeField, Range(0.02f, 0.2f)] protected float grabRadius = 0.07f;
        [SerializeField] protected GrabButton grabButton = GrabButton.Grip;
        [Tooltip("Button value needed to grab. Pressing must start near the control (no grabbing while already squeezing).")]
        [SerializeField, Range(0.1f, 1f)] protected float grabThreshold = 0.6f;
        [Tooltip("Button value below which the control is released (lower than grab threshold, so it doesn't flicker).")]
        [SerializeField, Range(0f, 0.9f)] protected float releaseThreshold = 0.35f;

        [Header("Feedback")]
        [SerializeField] protected Renderer highlightRenderer;
        [SerializeField] protected Color idleColor = new Color(0.85f, 0.85f, 0.85f);
        [SerializeField] protected Color hoverColor = new Color(1f, 0.85f, 0.3f);
        [SerializeField] protected Color grabbedColor = new Color(0.3f, 0.9f, 1f);
        [SerializeField] protected Color disabledColor = new Color(0.35f, 0.35f, 0.35f);
        [SerializeField, Range(0f, 1f)] protected float grabHaptic = 0.35f;
        [SerializeField, Range(0f, 1f)] protected float tickHaptic = 0.15f;

        [Header("Events")]
        public UnityEvent<float> onValueChanged;

        /// <summary>(control, newValue) — used by MiniMapInteractionController.</summary>
        public event Action<MiniMapControl, float> ValueChanged;
        public event Action<MiniMapControl> Grabbed;
        public event Action<MiniMapControl> Released;

        public ControlChannel Channel => channel;
        public float Value { get; private set; } = 0.5f;
        public bool IsGrabbed { get; private set; }
        public bool IsHovered { get; private set; }
        /// <summary>When false the control is greyed out and can't be grabbed.</summary>
        public bool Interactable { get; set; }

        protected HandSide hand = HandSide.Right;
        protected Transform handAnchor;
        bool buttonWasDown;
        MaterialPropertyBlock block;
        Color currentColor;
        static readonly int ColorId = Shader.PropertyToID("_Color");

        /// <summary>Which hand/controller may grab this control.</summary>
        public void SetHand(HandSide side, Transform anchor)
        {
            hand = side;
            handAnchor = anchor;
        }

        /// <summary>Sets the value (e.g. from the targeted object) without firing events.</summary>
        public void SetValueWithoutNotify(float value)
        {
            Value = Mathf.Clamp01(value);
            ApplyVisual(Value);
        }

        protected virtual void Start()
        {
            if (grabPoint == null) grabPoint = transform;
            ApplyVisual(Value);
            SetColor(disabledColor);
        }

        protected virtual void Update()
        {
            if (handAnchor == null || !Interactable)
            {
                if (IsGrabbed) EndGrab();
                IsHovered = false;
                SetColor(Interactable ? idleColor : disabledColor);
                buttonWasDown = handAnchor != null && MiniMapInput.GrabValue(hand, grabButton) >= grabThreshold;
                return;
            }

            float button = MiniMapInput.GrabValue(hand, grabButton);
            bool pressedNow = button >= grabThreshold;
            IsHovered = Vector3.Distance(handAnchor.position, grabPoint.position) <= grabRadius;

            if (!IsGrabbed && IsHovered && pressedNow && !buttonWasDown) BeginGrab();
            else if (IsGrabbed && button < releaseThreshold) EndGrab();

            if (IsGrabbed)
            {
                float newValue = Mathf.Clamp01(ComputeGrabbedValue());
                if (!Mathf.Approximately(newValue, Value))
                {
                    float old = Value;
                    Value = newValue;
                    ApplyVisual(Value);
                    if (ShouldTick(old, Value)) HapticPulser.Pulse(hand, tickHaptic, 0.02f);
                    onValueChanged?.Invoke(Value);
                    ValueChanged?.Invoke(this, Value);
                }
            }

            buttonWasDown = pressedNow;
            SetColor(IsGrabbed ? grabbedColor : IsHovered ? hoverColor : idleColor);
        }

        void BeginGrab()
        {
            IsGrabbed = true;
            OnGrabStarted();
            HapticPulser.Pulse(hand, grabHaptic, 0.05f);
            Grabbed?.Invoke(this);
        }

        void EndGrab()
        {
            IsGrabbed = false;
            Released?.Invoke(this);
        }

        void SetColor(Color c)
        {
            if (highlightRenderer == null || c == currentColor) return;
            currentColor = c;
            if (block == null) block = new MaterialPropertyBlock();
            highlightRenderer.GetPropertyBlock(block);
            block.SetColor(ColorId, c);
            highlightRenderer.SetPropertyBlock(block);
        }

        /// <summary>Called once when the hand grabs. Store reference positions/angles here.</summary>
        protected abstract void OnGrabStarted();
        /// <summary>Called every frame while grabbed. Return the new 0..1 value.</summary>
        protected abstract float ComputeGrabbedValue();
        /// <summary>Move the handle / rotate the knob to show the value.</summary>
        protected abstract void ApplyVisual(float value);
        /// <summary>Return true when a haptic tick should play between two values.</summary>
        protected abstract bool ShouldTick(float oldValue, float newValue);

        protected virtual void OnDrawGizmosSelected()
        {
            Transform p = grabPoint != null ? grabPoint : transform;
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.5f);
            Gizmos.DrawWireSphere(p.position, grabRadius);
        }
    }
}

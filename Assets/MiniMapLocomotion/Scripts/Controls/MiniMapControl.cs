using System;
using UnityEngine;
using UnityEngine.Events;

namespace MiniMapLocomotion
{
    /// <summary>
    /// Shared behaviour for the sliders and knobs on the board frame: grabbing with either hand that
    /// is not holding the board,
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
        [Tooltip("How close (m) a free controller has to be to grab.")]
        [SerializeField, Range(0.02f, 0.2f)] protected float grabRadius = 0.07f;
        [Tooltip("Grip (side button) or trigger. GripOrTrigger = either works.")]
        [SerializeField] protected GrabButton grabButton = GrabButton.GripOrTrigger;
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
        public Transform GrabPointTransform => grabPoint != null ? grabPoint : transform;
        public float Value { get; private set; } = 0.5f;
        public bool IsGrabbed { get; private set; }
        public bool IsHovered { get; private set; }
        /// <summary>When false the control is greyed out and can't be grabbed.</summary>
        public bool Interactable { get; set; }

        /// <summary>Hand currently grabbing (or last hovering) this control.</summary>
        protected HandSide hand = HandSide.Right;
        protected Transform handAnchor;
        readonly Transform[] anchors = new Transform[2];
        readonly bool[] buttonWasDown = new bool[2];
        MiniMapBoardController board;
        MaterialPropertyBlock block;
        Color currentColor;
        static readonly int ColorId = Shader.PropertyToID("_Color");

        static readonly System.Collections.Generic.List<MiniMapControl> all = new System.Collections.Generic.List<MiniMapControl>();

        /// <summary>
        /// True when an active control is within reach of this hand, so a grip press should grab the
        /// control instead of the board.
        /// </summary>
        public static bool AnyGrabbableBy(HandSide side, Vector3 handPos)
        {
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (c != null && c.Interactable && !c.IsGrabbed && c.isActiveAndEnabled &&
                    Vector3.Distance(handPos, c.GrabPosition) <= c.grabRadius)
                    return true;
            }
            return false;
        }

        Vector3 GrabPosition => grabPoint != null ? grabPoint.position : transform.position;

        protected virtual void OnEnable() => all.Add(this);
        protected virtual void OnDisable()
        {
            all.Remove(this);
            if (IsGrabbed) EndGrab();
        }

        /// <summary>Optional: restrict the control to one hand (kept for compatibility; both hands work by default).</summary>
        public void SetHand(HandSide side, Transform anchor)
        {
            anchors[(int)side] = anchor;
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
            board = GetComponentInParent<MiniMapBoardController>();
            for (int i = 0; i < 2; i++)
                if (anchors[i] == null) anchors[i] = MiniMapInput.FindHandAnchor((HandSide)i);
            ApplyVisual(Value);
            SetColor(disabledColor);
        }

        bool HandAvailable(int i) => anchors[i] != null && (board == null || !board.IsHeldBy((HandSide)i));

        protected virtual void Update()
        {
            if (!Interactable)
            {
                if (IsGrabbed) EndGrab();
                IsHovered = false;
                SetColor(disabledColor);
                for (int i = 0; i < 2; i++)
                    buttonWasDown[i] = anchors[i] != null && MiniMapInput.GrabValue((HandSide)i, grabButton) >= grabThreshold;
                return;
            }

            if (IsGrabbed && (handAnchor == null || MiniMapInput.GrabValue(hand, grabButton) < releaseThreshold))
                EndGrab();

            if (!IsGrabbed)
            {
                // Hover = the nearest free hand (not holding the board) within reach.
                IsHovered = false;
                float best = grabRadius;
                int bestHand = -1;
                for (int i = 0; i < 2; i++)
                {
                    if (!HandAvailable(i)) continue;
                    float d = Vector3.Distance(anchors[i].position, GrabPosition);
                    if (d <= best) { best = d; bestHand = i; }
                }
                if (bestHand >= 0)
                {
                    IsHovered = true;
                    hand = (HandSide)bestHand;
                    handAnchor = anchors[bestHand];
                    bool pressed = MiniMapInput.GrabValue(hand, grabButton) >= grabThreshold;
                    if (pressed && !buttonWasDown[bestHand]) BeginGrab();
                }
            }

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

            for (int i = 0; i < 2; i++)
                buttonWasDown[i] = anchors[i] != null && MiniMapInput.GrabValue((HandSide)i, grabButton) >= grabThreshold;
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

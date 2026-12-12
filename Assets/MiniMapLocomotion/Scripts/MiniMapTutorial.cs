using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace MiniMapLocomotion
{
    /// <summary>
    /// In-headset visual tutorial.
    ///  1. A panel above the board walks through the controls step by step; each step finishes when you
    ///     actually do it (grab, roll, brake, jump, level).
    ///  2. Labels on the controllers point at the button the current step needs ("TRIGGER", "GRIP (side
    ///     button)", "A / X", ...), with a line to the button.
    ///  3. Afterwards, contextual help: when a movable object is in range, the grip/trigger labels come
    ///     back and every usable slider/knob gets a label saying what it does.
    /// Everything is built at runtime; no prefabs needed.
    /// </summary>
    public class MiniMapTutorial : MonoBehaviour
    {
        [Header("References (auto-found when empty)")]
        [SerializeField] MiniMapBoardController board;
        [SerializeField] MiniMapBallLocomotion ball;
        [SerializeField] MiniMapInteractionController interaction;
        [SerializeField] SelectionTaskBoardBridge taskBridge;

        [Header("Behaviour")]
        [SerializeField] bool runTutorial = true;
        [Tooltip("Only run the step-by-step part the first time on this device (saved in PlayerPrefs).")]
        [SerializeField] bool onlyFirstLaunch = false;
        [Tooltip("Show the controller button labels the whole time, not just when they're needed.")]
        [SerializeField] bool alwaysShowControllerLabels = false;
        [Tooltip("Label every usable slider/knob while a movable object is in range.")]
        [SerializeField] bool showControlLabels = true;

        [Header("Look")]
        [SerializeField] float panelFontSize = 0.22f;
        [SerializeField] float labelFontSize = 0.13f;
        [SerializeField] Color highlightColor = new Color(1f, 0.85f, 0.25f);
        [SerializeField] Color labelColor = Color.white;
        [Tooltip("Panel position relative to the board (x right, y up, z forward, heading only).")]
        [SerializeField] Vector3 panelOffset = new Vector3(0f, 0.17f, 0.2f);

        const string PrefKey = "MiniMapTutorialDone";

        enum Button { Trigger, Grip, AX, Stick }

        struct Step
        {
            public string text;
            public Button button;
            public float minTime;
        }

        static readonly Step[] Steps =
        {
            new Step { text = "Welcome!\nHold both <b>TRIGGERS</b> (index fingers)\nto grab the map. One works too.", button = Button.Trigger },
            new Step { text = "Tilt the map to <b>roll</b>.\nTilt toward where you want to go.\nThe map always points like the world.", button = Button.Trigger },
            new Step { text = "Squeeze a <b>GRIP</b>\n(the side button under your middle finger)\nto <b>brake</b>.", button = Button.Grip },
            new Step { text = "Press <b>A</b> or <b>X</b> to <b>jump</b>.", button = Button.AX },
            new Step { text = "<b>Click a thumbstick</b>:\nwhile holding = level the map\nnot holding = call the map back", button = Button.Stick, minTime = 0f },
            new Step { text = "Near a movable object, the sliders and knobs\nlight up: use them with <b>GRIP</b> or <b>TRIGGER</b>\nof your free hand. Have fun!", button = Button.Grip, minTime = 5f },
        };

        int step = -1;
        float stepTimer;
        float rollTime;

        TextMeshPro panel;
        Transform panelRoot;
        readonly Dictionary<(HandSide, Button), Callout> callouts = new Dictionary<(HandSide, Button), Callout>();
        readonly List<(MiniMapControl control, TextMeshPro label)> controlLabels = new List<(MiniMapControl, TextMeshPro)>();
        Transform head;
        Material lineMaterial;

        class Callout
        {
            public Transform root;
            public TextMeshPro text;
            public LineRenderer line;
            public Transform anchor;
            public Vector3 buttonLocal;
        }

        void Start()
        {
            if (board == null) board = FindAnyObjectByType<MiniMapBoardController>();
            if (ball == null) ball = FindAnyObjectByType<MiniMapBallLocomotion>();
            if (interaction == null) interaction = FindAnyObjectByType<MiniMapInteractionController>();
            if (taskBridge == null) taskBridge = FindAnyObjectByType<SelectionTaskBoardBridge>();
            var rig = FindAnyObjectByType<OVRCameraRig>();
            head = rig != null ? rig.centerEyeAnchor : (Camera.main != null ? Camera.main.transform : null);

            var lineShader = Shader.Find("Sprites/Default");
            if (lineShader != null) lineMaterial = new Material(lineShader);

            BuildPanel();
            BuildCallouts();
            BuildControlLabels();

            bool skip = !runTutorial || (onlyFirstLaunch && PlayerPrefs.GetInt(PrefKey, 0) == 1);
            if (skip) EndTutorial(save: false);
            else GoToStep(0);
        }

        void OnDestroy()
        {
            if (lineMaterial != null) Destroy(lineMaterial);
            if (panelRoot != null) Destroy(panelRoot.gameObject);
            foreach (var c in callouts.Values) if (c.root != null) Destroy(c.root.gameObject);
            foreach (var (_, label) in controlLabels) if (label != null) Destroy(label.transform.parent.gameObject);
        }

        // ---------------------------------------------------------------- steps

        void GoToStep(int i)
        {
            step = i;
            stepTimer = 0f;
            rollTime = 0f;
            if (step >= Steps.Length) { EndTutorial(save: true); return; }
            panel.text = $"<size=70%><color=#FFD84A>Tutorial {step + 1}/{Steps.Length}</color></size>\n{Steps[step].text}";
            panelRoot.gameObject.SetActive(true);
            HapticPulser.Pulse(HandSide.Left, 0.2f, 0.04f);
            HapticPulser.Pulse(HandSide.Right, 0.2f, 0.04f);
        }

        void EndTutorial(bool save)
        {
            step = int.MaxValue;
            if (panelRoot != null) panelRoot.gameObject.SetActive(false);
            if (save) { PlayerPrefs.SetInt(PrefKey, 1); PlayerPrefs.Save(); }
        }

        bool TutorialRunning => step >= 0 && step < Steps.Length;

        /// <summary>Starts the step-by-step tutorial again (e.g. from a UI button or UnityEvent).</summary>
        public void Restart() => GoToStep(0);

        bool StepDone()
        {
            float horizontalSpeed = 0f;
            if (ball != null && ball.Body != null)
            {
                var v = ball.Body.linearVelocity;
                horizontalSpeed = new Vector2(v.x, v.z).magnitude;
            }
            switch (step)
            {
                case 0: return board != null && board.IsHeld && stepTimer > 0.6f;
                case 1:
                    if (horizontalSpeed > 1.5f) rollTime += Time.deltaTime;
                    return rollTime > 1.5f;
                case 2: return Mathf.Max(MiniMapInput.Grip(HandSide.Left), MiniMapInput.Grip(HandSide.Right)) > 0.8f;
                case 3: return MiniMapInput.PrimaryButtonDown(HandSide.Left) || MiniMapInput.PrimaryButtonDown(HandSide.Right);
                case 4: return MiniMapInput.ThumbstickClickDown(HandSide.Left) || MiniMapInput.ThumbstickClickDown(HandSide.Right);
                default: return stepTimer >= Steps[step].minTime;
            }
        }

        void Update()
        {
            if (TutorialRunning)
            {
                stepTimer += Time.deltaTime;
                if (StepDone()) GoToStep(step + 1);
            }
            UpdatePanelPose();
            UpdateCallouts();
            UpdateControlLabels();
        }

        // ---------------------------------------------------------------- panel

        void BuildPanel()
        {
            panelRoot = new GameObject("TutorialPanel").transform;
            panel = CreateText(panelRoot, panelFontSize, new Vector2(0.5f, 0.16f));
            panel.color = labelColor;
            // Dark backing card so the text reads against the sky.
            var card = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(card.GetComponent<Collider>());
            card.name = "Card";
            card.transform.SetParent(panelRoot, false);
            card.transform.localPosition = new Vector3(0f, 0f, 0.002f);
            card.transform.localScale = new Vector3(0.5f, 0.15f, 1f);
            var mr = card.GetComponent<MeshRenderer>();
            if (lineMaterial != null)
            {
                mr.sharedMaterial = lineMaterial;
                var block = new MaterialPropertyBlock();
                block.SetColor("_Color", new Color(0.05f, 0.07f, 0.1f, 0.75f));
                mr.SetPropertyBlock(block);
            }
            else mr.enabled = false;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void UpdatePanelPose()
        {
            if (panelRoot == null || !panelRoot.gameObject.activeSelf || board == null) return;
            Transform b = board.MapPivot != null ? board.MapPivot : board.transform;
            Vector3 fwd = Vector3.ProjectOnPlane(board.transform.forward, Vector3.up);
            Quaternion heading = fwd.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(fwd.normalized) : Quaternion.identity;
            panelRoot.position = b.position + heading * panelOffset;
            FaceHead(panelRoot);
        }

        // ---------------------------------------------------------------- controller callouts

        void BuildCallouts()
        {
            for (int h = 0; h < 2; h++)
            {
                var side = (HandSide)h;
                var anchor = MiniMapInput.FindHandAnchor(side);
                if (anchor == null) continue;
                float outward = side == HandSide.Left ? -1f : 1f; // labels sit on the outside of each controller
                float inward = -outward;
                // Button positions on a Touch Plus controller (controller anchor space, approximate).
                AddCallout(side, Button.Trigger, anchor, "TRIGGER\n<size=75%>hold map</size>", new Vector3(0f, -0.015f, 0.045f), new Vector3(outward * 0.09f, -0.04f, 0.07f));
                AddCallout(side, Button.Grip, anchor, "GRIP <size=75%>(side)</size>\n<size=75%>brake / sliders</size>", new Vector3(inward * 0.015f, -0.03f, 0.0f), new Vector3(inward * 0.1f, -0.06f, 0.0f));
                AddCallout(side, Button.AX, anchor, side == HandSide.Left ? "X\n<size=75%>jump</size>" : "A\n<size=75%>jump</size>", new Vector3(inward * 0.005f, 0.01f, -0.01f), new Vector3(inward * 0.03f, 0.08f, 0.0f));
                AddCallout(side, Button.Stick, anchor, "STICK CLICK\n<size=75%>level / recall</size>", new Vector3(outward * 0.01f, 0.015f, -0.02f), new Vector3(outward * 0.08f, 0.08f, -0.02f));
            }
        }

        void AddCallout(HandSide side, Button button, Transform anchor, string text, Vector3 buttonLocal, Vector3 labelLocal)
        {
            var root = new GameObject($"Callout_{side}_{button}").transform;
            root.SetParent(anchor, false);
            root.localPosition = labelLocal;
            var tmp = CreateText(root, labelFontSize, new Vector2(0.14f, 0.05f));
            LineRenderer line = null;
            if (lineMaterial != null)
            {
                line = root.gameObject.AddComponent<LineRenderer>();
                line.sharedMaterial = lineMaterial;
                line.positionCount = 2;
                line.useWorldSpace = true;
                line.startWidth = line.endWidth = 0.0015f;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
            }
            tmp.text = text;
            root.gameObject.SetActive(false);
            callouts[(side, button)] = new Callout { root = root, text = tmp, line = line, anchor = anchor, buttonLocal = buttonLocal };
        }

        void UpdateCallouts()
        {
            bool objectInRange = interaction != null && interaction.Target != null;
            bool taskZone = taskBridge != null && taskBridge.InTaskZone;
            Button? current = TutorialRunning ? Steps[step].button : (Button?)null;

            foreach (var kv in callouts)
            {
                var (side, button) = kv.Key;
                var c = kv.Value;
                bool needed = current.HasValue
                    ? button == current.Value
                    : alwaysShowControllerLabels
                      || (objectInRange && !board.IsHeldBy(side) && (button == Button.Grip || button == Button.Trigger))
                      || (taskZone && button == Button.AX);
                if (c.root.gameObject.activeSelf != needed) c.root.gameObject.SetActive(needed);
                if (!needed) continue;

                // Context text for the button while an object is in range / at the T task.
                if (!current.HasValue && objectInRange && button == Button.Trigger) c.text.text = "TRIGGER\n<size=75%>slider / knob</size>";
                else if (!current.HasValue && taskZone && button == Button.AX) c.text.text = (side == HandSide.Left ? "X" : "A") + "\n<size=75%>start / done</size>";
                else if (current.HasValue && button == Button.Trigger) c.text.text = "TRIGGER\n<size=75%>hold map</size>";
                else if (current.HasValue && button == Button.AX) c.text.text = (side == HandSide.Left ? "X" : "A") + "\n<size=75%>jump</size>";

                float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 6f);
                c.text.color = current.HasValue ? Color.Lerp(labelColor, highlightColor, pulse) : highlightColor;
                FaceHead(c.root);
                if (c.line != null)
                {
                    c.line.startColor = c.line.endColor = c.text.color;
                    c.line.SetPosition(0, c.root.position);
                    c.line.SetPosition(1, c.anchor.TransformPoint(c.buttonLocal));
                }
            }
        }

        // ---------------------------------------------------------------- slider / knob labels

        void BuildControlLabels()
        {
            if (interaction == null || interaction.Controls == null) return;
            foreach (var control in interaction.Controls)
            {
                if (control == null) continue;
                // Not parented to the control: knob caps are scaled down and would shrink the text.
                var go = new GameObject("TutorialLabel_" + control.name);
                var tmp = CreateText(go.transform, labelFontSize * 0.8f, new Vector2(0.12f, 0.03f));
                tmp.text = ChannelText(control.Channel);
                tmp.color = highlightColor;
                go.SetActive(false);
                controlLabels.Add((control, tmp));
            }
        }

        static string ChannelText(ControlChannel c)
        {
            switch (c)
            {
                case ControlChannel.SliderX: return "slide: left / right";
                case ControlChannel.SliderVertical: return "slide: up / down";
                case ControlChannel.KnobYaw: return "twist: turn";
                default: return "twist: tip";
            }
        }

        void UpdateControlLabels()
        {
            foreach (var (control, label) in controlLabels)
            {
                if (control == null || label == null) continue;
                bool show = showControlLabels && control.Interactable && !control.IsGrabbed;
                var root = label.transform.parent.gameObject;
                if (root.activeSelf != show) root.SetActive(show);
                if (!show) continue;
                // Float just above the control, facing the player.
                label.transform.parent.position = control.GrabPointTransform.position + Vector3.up * 0.03f;
                FaceHead(label.transform.parent);
            }
        }

        // ---------------------------------------------------------------- helpers

        TextMeshPro CreateText(Transform parent, float size, Vector2 rect)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.rectTransform.sizeDelta = rect;
            tmp.fontSize = size;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.richText = true;
            tmp.outlineWidth = 0.15f;
            tmp.outlineColor = new Color32(0, 0, 0, 200);
            return tmp;
        }

        void FaceHead(Transform t)
        {
            if (head == null) return;
            Vector3 away = t.position - head.position;
            if (away.sqrMagnitude > 1e-6f) t.rotation = Quaternion.LookRotation(away, Vector3.up);
        }
    }
}

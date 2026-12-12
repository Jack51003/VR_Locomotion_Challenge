using UnityEngine;

namespace MiniMapLocomotion
{
    /// <summary>Which physical hand/controller something refers to.</summary>
    public enum HandSide { Left, Right }

    /// <summary>Which controller button is used to grab a mini-map control.</summary>
    public enum GrabButton { Grip, IndexTrigger, GripOrTrigger }

    /// <summary>
    /// Small static wrapper around OVRInput so the rest of the mini-map code never deals
    /// with OVRInput enums directly. Swap this file out if you ever move to another input stack.
    /// </summary>
    public static class MiniMapInput
    {
        public static OVRInput.Controller ToController(HandSide side) =>
            side == HandSide.Left ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;

        public static HandSide Other(HandSide side) => side == HandSide.Left ? HandSide.Right : HandSide.Left;

        public static float Grip(HandSide side) =>
            OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, ToController(side));

        public static float IndexTrigger(HandSide side) =>
            OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, ToController(side));

        /// <summary>A / X (bottom face button) on the given controller.</summary>
        public static bool PrimaryButtonDown(HandSide side) =>
            OVRInput.GetDown(OVRInput.Button.One, ToController(side));

        /// <summary>Thumbstick click on the given controller.</summary>
        public static bool ThumbstickClickDown(HandSide side) =>
            OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick, ToController(side));

        public static float GrabValue(HandSide side, GrabButton button)
        {
            switch (button)
            {
                case GrabButton.Grip: return Grip(side);
                case GrabButton.IndexTrigger: return IndexTrigger(side);
                default: return Mathf.Max(Grip(side), IndexTrigger(side));
            }
        }

        /// <summary>
        /// Starts a short vibration. OVR keeps vibrating until told otherwise, so pair this with
        /// <see cref="HapticPulser"/> (which stops it after the duration).
        /// </summary>
        public static void Vibrate(HandSide side, float amplitude, float frequency = 1f)
        {
            OVRInput.SetControllerVibration(frequency, Mathf.Clamp01(amplitude), ToController(side));
        }

        public static void StopVibration(HandSide side)
        {
            OVRInput.SetControllerVibration(0f, 0f, ToController(side));
        }

        /// <summary>
        /// Finds the left/right controller anchor of the OVRCameraRig in the scene
        /// (falls back to the hand anchor if the controller anchor is missing).
        /// </summary>
        public static Transform FindHandAnchor(HandSide side)
        {
            var rig = Object.FindAnyObjectByType<OVRCameraRig>();
            if (rig == null) return null;
            if (side == HandSide.Left)
                return rig.leftControllerAnchor != null ? rig.leftControllerAnchor : rig.leftHandAnchor;
            return rig.rightControllerAnchor != null ? rig.rightControllerAnchor : rig.rightHandAnchor;
        }
    }
}

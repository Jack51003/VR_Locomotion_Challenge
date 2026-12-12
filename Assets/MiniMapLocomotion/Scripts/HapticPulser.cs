using UnityEngine;

namespace MiniMapLocomotion
{
    /// <summary>
    /// Fire-and-forget haptic pulses. OVRInput vibration keeps going until it is stopped,
    /// so this tiny auto-created singleton counts down and stops it. You never add it by hand.
    /// </summary>
    public class HapticPulser : MonoBehaviour
    {
        static HapticPulser instance;
        readonly float[] stopTime = new float[2];

        public static void Pulse(HandSide side, float amplitude, float duration)
        {
            if (amplitude <= 0f || duration <= 0f) return;
            if (instance == null)
            {
                var go = new GameObject("[HapticPulser]");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<HapticPulser>();
            }
            MiniMapInput.Vibrate(side, amplitude);
            instance.stopTime[(int)side] = Time.unscaledTime + duration;
        }

        void Update()
        {
            for (int i = 0; i < 2; i++)
            {
                if (stopTime[i] > 0f && Time.unscaledTime >= stopTime[i])
                {
                    stopTime[i] = 0f;
                    MiniMapInput.StopVibration((HandSide)i);
                }
            }
        }

        void OnDisable()
        {
            MiniMapInput.StopVibration(HandSide.Left);
            MiniMapInput.StopVibration(HandSide.Right);
        }
    }
}

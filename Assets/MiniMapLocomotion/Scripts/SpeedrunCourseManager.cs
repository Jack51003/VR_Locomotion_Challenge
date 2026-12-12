using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Events;

namespace MiniMapLocomotion
{
    /// <summary>
    /// Lightweight speedrun layer: run timer, coin counter, split times, fall counter and a saved
    /// personal best, shown on a text on the board.
    ///
    /// Two ways to drive it:
    ///  • With the existing <see cref="ParkourCounter"/> assigned it simply mirrors that (banners start,
    ///    split and finish the run; coins are counted there) and adds splits/best/falls on top.
    ///  • Without it, <see cref="CourseTrigger"/> volumes (Start / Checkpoint / Finish / Coin) call the
    ///    public methods below, for new courses you build yourself.
    /// </summary>
    public class SpeedrunCourseManager : MonoBehaviour
    {
        [Header("Source")]
        [Tooltip("Optional. If set, timer/coins/stages come from the existing parkour game logic.")]
        [SerializeField] ParkourCounter parkourCounter;

        [Header("Display")]
        [Tooltip("Text on the board (TextMeshPro).")]
        [SerializeField] TMPro.TMP_Text hudText;
        [SerializeField] bool showFalls = true;
        [SerializeField] bool showLastSplit = true;
        [Tooltip("Total coins on the course, for the 'x / total' display. 0 = just show the count.")]
        [SerializeField] int totalCoins = 69;

        [Header("Personal best")]
        [Tooltip("PlayerPrefs key for the best time. Change it per course.")]
        [SerializeField] string bestTimeKey = "MiniMapParkour.BestTime";

        [Header("Events")]
        public UnityEvent onRunStarted;
        public UnityEvent<float> onRunFinished;
        public UnityEvent<int> onCoinCollected;
        public UnityEvent<float> onSplit;

        public bool IsRunning { get; private set; }
        public float ElapsedTime { get; private set; }
        public int Coins { get; private set; }
        public int Falls { get; private set; }
        public float BestTime { get; private set; }
        public IReadOnlyList<float> Splits => splits;

        readonly List<float> splits = new List<float>();
        readonly StringBuilder sb = new StringBuilder(128);
        bool finished;
        bool counterWasRunning;
        string lastStage = "";
        int lastCoinCount;
        string finishMessage = "";

        void Start()
        {
            BestTime = PlayerPrefs.GetFloat(bestTimeKey, 0f);
            UpdateHud();
        }

        void Update()
        {
            if (parkourCounter != null) MirrorParkourCounter();
            else if (IsRunning) ElapsedTime += Time.deltaTime;
            UpdateHud();
        }

        void MirrorParkourCounter()
        {
            bool running = parkourCounter.parkourStart;
            if (running && !counterWasRunning && !finished) BeginRun();
            if (!running && counterWasRunning && IsRunning) EndRun(parkourCounter.timeCounter);
            counterWasRunning = running;

            if (IsRunning) ElapsedTime = parkourCounter.timeCounter;

            if (parkourCounter.coinCount != lastCoinCount)
            {
                lastCoinCount = parkourCounter.coinCount;
                Coins = lastCoinCount;
                onCoinCollected?.Invoke(Coins);
            }

            var loco = parkourCounter.locomotionTech;
            if (loco != null && loco.stage != lastStage)
            {
                if (IsRunning && !string.IsNullOrEmpty(lastStage)) AddSplit();
                lastStage = loco.stage;
            }
        }

        // ------------------------------------------------------------------ public API (CourseTrigger)

        public void StartRun()
        {
            if (parkourCounter != null) return; // ParkourCounter's start banner is in charge
            ElapsedTime = 0f;
            Coins = 0;
            BeginRun();
        }

        public void Checkpoint()
        {
            if (parkourCounter != null || !IsRunning) return;
            AddSplit();
        }

        public void FinishRun()
        {
            if (parkourCounter != null || !IsRunning) return;
            EndRun(ElapsedTime);
        }

        public void RegisterCoin()
        {
            if (parkourCounter != null) return; // counted by LocomotionTechnique
            Coins++;
            onCoinCollected?.Invoke(Coins);
        }

        public void RegisterFall() => Falls++;

        /// <summary>Clears the run (best time is kept).</summary>
        public void ResetRun()
        {
            IsRunning = false;
            finished = false;
            ElapsedTime = 0f;
            Coins = 0;
            Falls = 0;
            splits.Clear();
            finishMessage = "";
        }

        [ContextMenu("Clear Best Time")]
        public void ClearBestTime()
        {
            PlayerPrefs.DeleteKey(bestTimeKey);
            BestTime = 0f;
        }

        // ------------------------------------------------------------------ internals

        void BeginRun()
        {
            IsRunning = true;
            finished = false;
            Falls = 0;
            splits.Clear();
            finishMessage = "";
            onRunStarted?.Invoke();
        }

        void AddSplit()
        {
            splits.Add(ElapsedTime);
            onSplit?.Invoke(ElapsedTime);
        }

        void EndRun(float time)
        {
            IsRunning = false;
            finished = true;
            ElapsedTime = time;
            // The finish banner may already have added this split through the stage change.
            if (splits.Count == 0 || Mathf.Abs(splits[splits.Count - 1] - time) > 0.01f) splits.Add(time);
            bool newBest = BestTime <= 0f || time < BestTime;
            float delta = BestTime > 0f ? time - BestTime : 0f;
            if (newBest)
            {
                BestTime = time;
                PlayerPrefs.SetFloat(bestTimeKey, time);
                PlayerPrefs.Save();
            }
            finishMessage = newBest
                ? (delta < 0f ? $"NEW BEST! ({FormatDelta(delta)})" : "NEW BEST!")
                : $"Finished ({FormatDelta(delta)})";
            onRunFinished?.Invoke(time);
        }

        void UpdateHud()
        {
            if (hudText == null) return;
            sb.Clear();
            sb.Append(FormatTime(ElapsedTime));
            sb.Append("   coins ").Append(Coins);
            if (totalCoins > 0) sb.Append('/').Append(totalCoins);
            if (showFalls && Falls > 0) sb.Append("   falls ").Append(Falls);
            sb.Append('\n');
            if (finished) sb.Append(finishMessage).Append("   ");
            else if (showLastSplit && splits.Count > 0)
                sb.Append("split ").Append(FormatTime(splits[splits.Count - 1])).Append("   ");
            if (BestTime > 0f) sb.Append("best ").Append(FormatTime(BestTime));
            hudText.SetText(sb);
        }

        public static string FormatTime(float t)
        {
            if (t < 0f) t = 0f;
            int minutes = (int)(t / 60f);
            float seconds = t - minutes * 60f;
            return $"{minutes}:{seconds:00.00}";
        }

        static string FormatDelta(float d) => (d < 0f ? "-" : "+") + Mathf.Abs(d).ToString("0.00") + "s";
    }
}

using UnityEngine;
using UnityEngine.UI;

namespace JumpingSquat
{
    /// <summary>
    /// Shows the right screen for each GameState and keeps texts up to date.
    /// References are normal Inspector fields; the "Runner > Build Game Scene" tool fills
    /// them automatically (AutoBind) from the object names it creates.
    /// </summary>
    public class UIManager : MonoBehaviour
    {
        [Header("Screens")]
        public GameObject menuScreen, settingsPanel, prepScreen, countdownScreen, hudScreen, pauseScreen, resultsScreen;

        [Header("Menu")]
        public Button playButton, settingsButton, exerciseButton;
        public Text bestScoreText;

        [Header("Settings")]
        public Button durationButton, targetButton, soundButton, closeSettingsButton;
        public Text durationText, targetText, soundText;

        [Header("Preparation")]
        public Text statusText, instructionsText;
        public Image statusDot, calibrationFill;
        public Button readyButton, prepBackButton;

        [Header("Countdown")]
        public Text countdownText;

        [Header("HUD")]
        public Text timerText, scoreText, repsText, promptText, warningText, feedbackText;
        public Button pauseButton;

        [Header("Pause")]
        public Button resumeButton, quitButton;

        [Header("Results")]
        public Text resultTitleText, finalScoreText, resultRepsText, resultDurationText, resultDetailText;
        public Button replayButton, resultsMenuButton;

        [Header("Other")]
        public AudioManager audioManager;

        static readonly int[] Durations = { 60, 90, 120, 180 };
        static readonly int[] Targets = { 0, 20, 30, 50 };
        static readonly Color Green = new Color(0.30f, 0.85f, 0.45f);
        static readonly Color Orange = new Color(1f, 0.62f, 0.15f);
        static readonly Color Red = new Color(0.95f, 0.30f, 0.30f);

        GameManager _gm;
        PoseDetectionManager _pd;

        void Start()
        {
            _gm = GameManager.Instance;
            _pd = PoseDetectionManager.Instance;

            Bind(playButton, () => _gm.GoToPreparation());
            Bind(exerciseButton, () => { });
            Bind(settingsButton, () => settingsPanel.SetActive(true));
            Bind(closeSettingsButton, () => settingsPanel.SetActive(false));
            Bind(durationButton, CycleDuration);
            Bind(targetButton, CycleTarget);
            Bind(soundButton, () => { if (audioManager) audioManager.Muted = !audioManager.Muted; RefreshSettings(); });
            Bind(readyButton, () => _gm.StartCountdown());
            Bind(prepBackButton, () => _gm.GoToMenu());
            Bind(pauseButton, () => _gm.Pause());
            Bind(resumeButton, () => _gm.Resume());
            Bind(quitButton, () => _gm.GoToMenu());
            Bind(replayButton, () => _gm.Replay());
            Bind(resultsMenuButton, () => _gm.GoToMenu());

            _gm.OnObstacleCleared += () => Feedback("Nice!", Green);
            _gm.OnObstacleHit += () => Feedback("Ouch!", Red);
            _gm.OnRepCounted += () => Feedback("+10  Jumping squat!", Orange);
            _gm.OnStateChanged += Show;
            _gm.OnStatsChanged += RefreshStats;
            settingsPanel.SetActive(false);
            RefreshSettings();
            Show(_gm.State);
        }

        void Bind(Button b, UnityEngine.Events.UnityAction a)
        {
            if (b == null) return;
            b.onClick.AddListener(() => { if (audioManager) audioManager.Click(); a(); });
        }

        void Show(GameState s)
        {
            menuScreen.SetActive(s == GameState.Menu);
            prepScreen.SetActive(s == GameState.Preparation);
            countdownScreen.SetActive(s == GameState.Countdown);
            hudScreen.SetActive(s == GameState.Playing || s == GameState.Paused || s == GameState.Countdown);
            pauseScreen.SetActive(s == GameState.Paused);
            resultsScreen.SetActive(s == GameState.Results);
            if (s != GameState.Menu) settingsPanel.SetActive(false);

            if (s == GameState.Menu && bestScoreText)
                bestScoreText.text = _gm.BestScore > 0 ? $"Best score  {_gm.BestScore}" : "";
            if (s == GameState.Results) FillResults();
            RefreshStats();
        }

        float _feedbackUntil;

        void Feedback(string msg, Color c)
        {
            if (feedbackText == null) return;
            feedbackText.text = msg;
            feedbackText.color = c;
            _feedbackUntil = Time.unscaledTime + 0.9f;
        }

        void Update()
        {
            if (_gm == null) return;
            if (feedbackText != null && feedbackText.text != "" && Time.unscaledTime > _feedbackUntil)
                feedbackText.text = "";
            switch (_gm.State)
            {
                case GameState.Preparation: UpdatePreparation(); break;
                case GameState.Countdown:
                    countdownText.text = Mathf.CeilToInt(Mathf.Max(0.01f, _gm.CountdownLeft)).ToString();
                    break;
                case GameState.Playing: UpdateHud(); break;
            }
        }

        // ---------------- preparation ----------------

        void UpdatePreparation()
        {
            if (_pd == null) { statusText.text = "No detector in scene"; return; }
            var r = _pd.Recognizer;
            string msg; Color c;
            if (!string.IsNullOrEmpty(_pd.CameraError)) { msg = _pd.CameraError; c = Red; }
            else if (!_pd.CameraRunning) { msg = "Starting camera..."; c = Orange; }
            else switch (r.Status)
            {
                case BodyStatus.NoBody: msg = "No one detected - step into the frame"; c = Red; break;
                case BodyStatus.PartialBody: msg = "Step back: head to feet must be visible"; c = Orange; break;
                case BodyStatus.Calibrating: msg = "Hold still... calibrating"; c = Orange; break;
                default: msg = "Ready! Body detected"; c = Green; break;
            }
            statusText.text = msg;
            if (statusDot) statusDot.color = c;
            if (calibrationFill)
                calibrationFill.fillAmount = r.Status == BodyStatus.Ready ? 1f :
                    r.Status == BodyStatus.Calibrating ? r.CalibrationProgress : 0f;
            readyButton.interactable = _pd.IsReadyToPlay;
        }

        // ---------------- HUD ----------------

        void UpdateHud()
        {
            int t = Mathf.CeilToInt(_gm.TimeLeft);
            timerText.text = $"{t / 60}:{t % 60:00}";

            // obstacle prompt
            string prompt = "";
            var env = _gm.Environment;
            if (env != null)
            {
                var o = env.NextObstacle(out float d);
                if (o != null && env.Speed > 0.1f && d / env.Speed < 2.2f)
                {
                    bool jump = o.requiredAction == ObstacleAction.Jump;
                    prompt = jump ? "JUMP!" : "SQUAT!";
                    promptText.color = jump ? new Color(0.35f, 0.8f, 1f) : Orange;
                }
            }
            promptText.text = prompt;

            // tracking warning
            bool lost = _pd != null && _pd.CameraRunning && _pd.Recognizer.Status != BodyStatus.Ready;
            warningText.text = lost ? "Body not detected - step back into the frame" : "";
        }

        void RefreshStats()
        {
            if (_gm == null) return;
            scoreText.text = _gm.Score.ToString();
            repsText.text = _gm.TargetReps > 0 ? $"{_gm.Reps} / {_gm.TargetReps}" : _gm.Reps.ToString();
        }

        void FillResults()
        {
            resultTitleText.text = _gm.CompletedTarget ? "Goal reached!" : "Workout complete";
            finalScoreText.text = _gm.Score.ToString();
            resultRepsText.text = _gm.Reps.ToString();
            int d = Mathf.RoundToInt(_gm.Elapsed);
            resultDurationText.text = $"{d / 60}:{d % 60:00}";
            string best = _gm.Score >= _gm.BestScore && _gm.Score > 0 ? "  -  New best!" : $"  -  Best {_gm.BestScore}";
            resultDetailText.text = $"Obstacles cleared {_gm.Cleared}   Hits {_gm.Hits}{best}";
        }

        // ---------------- settings ----------------

        void CycleDuration()
        {
            int i = System.Array.IndexOf(Durations, _gm.SessionSeconds);
            _gm.SessionSeconds = Durations[(i + 1) % Durations.Length];
            PlayerPrefs.SetInt("session_seconds", _gm.SessionSeconds);
            RefreshSettings();
        }

        void CycleTarget()
        {
            int i = System.Array.IndexOf(Targets, _gm.TargetReps);
            _gm.TargetReps = Targets[(i + 1) % Targets.Length];
            RefreshSettings();
        }

        void RefreshSettings()
        {
            if (_gm == null) return;
            if (durationText) durationText.text = $"Session: {_gm.SessionSeconds / 60}:{_gm.SessionSeconds % 60:00}";
            if (targetText) targetText.text = _gm.TargetReps > 0 ? $"Goal: {_gm.TargetReps} reps" : "Goal: timer only";
            if (soundText) soundText.text = audioManager && audioManager.Muted ? "Sound: OFF" : "Sound: ON";
        }

        // ---------------- editor helper ----------------

        /// <summary>Fill every field from child object names (used by the scene builder).</summary>
        public void AutoBind()
        {
            foreach (var f in GetType().GetFields())
            {
                if (f.GetValue(this) is Object o && o != null) continue;
                var t = FindDeep(transform, f.Name);
                if (t == null) continue;
                if (f.FieldType == typeof(GameObject)) f.SetValue(this, t.gameObject);
                else if (typeof(Component).IsAssignableFrom(f.FieldType)) f.SetValue(this, t.GetComponent(f.FieldType));
            }
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root)
            {
                var r = FindDeep(c, name);
                if (r != null) return r;
            }
            return null;
        }
    }
}

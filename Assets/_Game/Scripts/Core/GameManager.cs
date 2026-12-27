using System;
using UnityEngine;

namespace JumpingSquat
{
    public enum GameState { Menu, Preparation, Countdown, Playing, Paused, Results }

    /// <summary>
    /// Session flow, timer, score and completion. Owns no UI and no MediaPipe code:
    /// UIManager listens to its events, PoseDetectionManager feeds it rep events.
    /// </summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        [Header("References")]
        [SerializeField] PlayerController player;
        [SerializeField] CollisionController collision;
        [SerializeField] EnvironmentController environment;

        [Header("Session")]
        [SerializeField] int sessionSeconds = 90;
        [Tooltip("Session also ends when this many jumping squats are done (0 = timer only).")]
        [SerializeField] int targetReps = 30;
        [SerializeField] float countdownSeconds = 3f;

        [Header("Score")]
        [SerializeField] int pointsPerRep = 10;
        [SerializeField] int pointsPerObstacle = 5;
        [SerializeField] int penaltyPerHit = 5;

        public event Action<GameState> OnStateChanged;
        public event Action OnStatsChanged;
        public event Action OnRepCounted;
        public event Action OnObstacleCleared;
        public event Action OnObstacleHit;

        public GameState State { get; private set; } = GameState.Menu;
        public int SessionSeconds { get => sessionSeconds; set => sessionSeconds = Mathf.Max(10, value); }
        public int TargetReps { get => targetReps; set => targetReps = Mathf.Max(0, value); }
        public float TimeLeft { get; private set; }
        public float Elapsed { get; private set; }
        public float CountdownLeft { get; private set; }
        public int Reps { get; private set; }
        public int Cleared { get; private set; }
        public int Hits { get; private set; }
        public int Score { get; private set; }
        public int BestScore { get; private set; }
        public bool CompletedTarget { get; private set; }
        public EnvironmentController Environment => environment;

        PoseDetectionManager _pd;

        void Awake()
        {
            Instance = this;
            Application.targetFrameRate = 60;
            UnityEngine.Screen.sleepTimeout = SleepTimeout.NeverSleep;
            BestScore = PlayerPrefs.GetInt("best_score", 0);
            sessionSeconds = PlayerPrefs.GetInt("session_seconds", sessionSeconds);
        }

        void Start()
        {
            _pd = PoseDetectionManager.Instance;
            if (_pd != null) _pd.OnRep += HandleRep;
            if (collision != null)
            {
                collision.OnObstacleCleared += _ => { Cleared++; Score += pointsPerObstacle; OnObstacleCleared?.Invoke(); OnStatsChanged?.Invoke(); };
                collision.OnObstacleHit += _ => { Hits++; Score = Mathf.Max(0, Score - penaltyPerHit); OnObstacleHit?.Invoke(); OnStatsChanged?.Invoke(); };
            }
            GoToMenu();
        }

        void OnDestroy()
        {
            if (_pd != null) _pd.OnRep -= HandleRep;
            if (Instance == this) Instance = null;
        }

        // ---------------- flow (called by UI buttons) ----------------

        public void GoToMenu()
        {
            Time.timeScale = 1f;
            environment.ResetRun();
            environment.SetMoving(false);
            collision.SetActive(false);
            player.SetRunning(false);
            SetState(GameState.Menu);
        }

        public void GoToPreparation()
        {
            Time.timeScale = 1f;
            SetState(GameState.Preparation);
        }

        /// <summary>"Ready" button on the preparation screen.</summary>
        public void StartCountdown()
        {
            Reps = Cleared = Hits = Score = 0;
            Elapsed = 0f;
            TimeLeft = sessionSeconds;
            CompletedTarget = false;
            CountdownLeft = countdownSeconds;
            _pd?.Recognizer.ResetReps();
            environment.ResetRun();
            player.SetRunning(false);
            OnStatsChanged?.Invoke();
            SetState(GameState.Countdown);
        }

        public void Pause()
        {
            if (State != GameState.Playing) return;
            Time.timeScale = 0f;
            SetState(GameState.Paused);
        }

        public void Resume()
        {
            if (State != GameState.Paused) return;
            Time.timeScale = 1f;
            SetState(GameState.Playing);
        }

        public void Replay()
        {
            Time.timeScale = 1f;
            // stay calibrated: go straight to the countdown
            StartCountdown();
        }

        // ---------------- loop ----------------

        void Update()
        {
            switch (State)
            {
                case GameState.Countdown:
                    CountdownLeft -= Time.deltaTime;
                    if (CountdownLeft <= 0f) BeginPlaying();
                    break;

                case GameState.Playing:
                    Elapsed += Time.deltaTime;
                    TimeLeft = Mathf.Max(0f, sessionSeconds - Elapsed);
                    if (TimeLeft <= 0f) Finish(false);
                    break;
            }
        }

        void BeginPlaying()
        {
            environment.SetMoving(true);
            collision.SetActive(true);
            player.SetRunning(true);
            SetState(GameState.Playing);
        }

        void HandleRep()
        {
            if (State != GameState.Playing) return;
            Reps++;
            Score += pointsPerRep;
            OnRepCounted?.Invoke();
            OnStatsChanged?.Invoke();
            if (targetReps > 0 && Reps >= targetReps) Finish(true);
        }

        void Finish(bool completed)
        {
            CompletedTarget = completed;
            environment.SetMoving(false);
            collision.SetActive(false);
            player.SetRunning(false);
            if (Score > BestScore)
            {
                BestScore = Score;
                PlayerPrefs.SetInt("best_score", BestScore);
                PlayerPrefs.Save();
            }
            SetState(GameState.Results);
        }

        void SetState(GameState s)
        {
            State = s;
            OnStateChanged?.Invoke(s);
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) Pause();
        }
    }
}

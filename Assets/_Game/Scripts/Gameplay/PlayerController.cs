using UnityEngine;

namespace JumpingSquat
{
    public enum PlayerState { Idle, Running, Ducking, Jumping, Hit }

    /// <summary>
    /// Drives the runner character from gesture events.
    /// Squat -> duck (stays low while the real user stays low), Jump -> jump arc.
    /// Never reads MediaPipe directly: it only subscribes to PoseDetectionManager events.
    /// Attach to the Player root. The child model holds the Animator (Generic rig).
    /// </summary>
    [RequireComponent(typeof(CapsuleCollider))]
    public class PlayerController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] Animator animator;
        [SerializeField] Transform model;              // visual child that is lifted during jumps
        [SerializeField] EnvironmentController environment;

        [Header("Jump")]
        [SerializeField] float jumpHeight = 1.1f;
        [SerializeField] float jumpDuration = 0.9f;

        [Header("Duck")]
        [SerializeField] float minDuckTime = 0.8f;
        [SerializeField] float duckHeight = 1.0f;
        [SerializeField] float standHeight = 1.8f;
        [Tooltip("Ignore a jump while ducking if a squat obstacle is this close (a jumping squat must not jump into the barrier).")]
        [SerializeField] float protectDuckDistance = 4f;
        [Tooltip("Normalized time of the Squat clip where the character is lowest; the pose is held there while the user stays down.")]
        [SerializeField, Range(0f, 1f)] float squatHoldPoint = 0.4f;

        [Header("Grace windows (seconds)")]
        [SerializeField] float airGrace = 0.15f;
        [SerializeField] float duckGrace = 0.15f;

        public PlayerState State { get; private set; } = PlayerState.Idle;
        public bool IsAirborne => State == PlayerState.Jumping || Time.time - _lastAirTime < airGrace;
        public bool IsDucking => State == PlayerState.Ducking || Time.time - _lastDuckTime < duckGrace;

        CapsuleCollider _capsule;
        bool _running;
        float _stateTime, _lastAirTime = -99, _lastDuckTime = -99, _hitUntil;
        bool _userStillLow;
        PoseDetectionManager _pd;

        static readonly int IdleState = Animator.StringToHash("Idle");
        static readonly int RunState = Animator.StringToHash("Run");
        static readonly int SquatState = Animator.StringToHash("Squat");
        static readonly int JumpState = Animator.StringToHash("Jump");
        static readonly int LandingState = Animator.StringToHash("Landing");
        static readonly int HitState = Animator.StringToHash("Hit");

        void Awake()
        {
            _capsule = GetComponent<CapsuleCollider>();
            if (animator != null) animator.applyRootMotion = false;
            SetCapsule(standHeight);
        }

        void OnEnable()
        {
            _pd = PoseDetectionManager.Instance;
            if (_pd == null) _pd = FindAnyObjectByType<PoseDetectionManager>();
            if (_pd == null) return;
            _pd.OnSquat += HandleSquat;
            _pd.OnSquatEnd += HandleSquatEnd;
            _pd.OnJump += HandleJump;
        }

        void OnDisable()
        {
            if (_pd == null) return;
            _pd.OnSquat -= HandleSquat;
            _pd.OnSquatEnd -= HandleSquatEnd;
            _pd.OnJump -= HandleJump;
        }

        /// <summary>Called by GameManager when the run starts / stops.</summary>
        public void SetRunning(bool running)
        {
            _running = running;
            if (animator != null) animator.speed = 1f;
            ResetPose();
            Play(running ? RunState : IdleState, 0.2f);
            State = running ? PlayerState.Running : PlayerState.Idle;
        }

        public void ResetPose()
        {
            if (model != null) model.localPosition = Vector3.zero;
            SetCapsule(standHeight);
            _userStillLow = false;
        }

        // ---------------- gesture handlers ----------------

        void HandleSquat()
        {
            _userStillLow = true;
            if (!_running || State == PlayerState.Hit || State == PlayerState.Jumping) return;
            EnterState(PlayerState.Ducking);
            SetCapsule(duckHeight);
            Play(SquatState, 0.08f);
        }

        void HandleSquatEnd() => _userStillLow = false;

        void HandleJump()
        {
            _userStillLow = false;
            if (!_running || State == PlayerState.Hit || State == PlayerState.Jumping) return;

            // Conflict rule: during a jumping squat, keep ducking if a barrier is about to pass.
            if (State == PlayerState.Ducking && environment != null &&
                environment.NextObstacleWithin(protectDuckDistance, ObstacleAction.Squat))
                return;

            EnterStateClean(PlayerState.Jumping);
            SetCapsule(standHeight);
            Play(JumpState, 0.05f);
        }

        // ---------------- called by CollisionController ----------------

        public void OnHit()
        {
            if (Time.time < _hitUntil) return;
            _hitUntil = Time.time + 1.0f;
            if (model != null) model.localPosition = Vector3.zero;
            SetCapsule(standHeight);
            EnterStateClean(PlayerState.Hit);
            Play(HitState, 0.05f);
        }

        public bool IsInvulnerable => Time.time < _hitUntil;

        // ---------------- update ----------------

        void Update()
        {
            _stateTime += Time.deltaTime;
            switch (State)
            {
                case PlayerState.Jumping:
                    _lastAirTime = Time.time;
                    float t = _stateTime / jumpDuration;
                    if (model != null) model.localPosition = new Vector3(0, jumpHeight * 4f * t * (1f - t), 0);
                    if (t >= 1f)
                    {
                        if (model != null) model.localPosition = Vector3.zero;
                        Play(LandingState, 0.05f);
                        EnterState(PlayerState.Running);
                        _landingTimer = 0.35f;
                    }
                    break;

                case PlayerState.Ducking:
                    _lastDuckTime = Time.time;
                    HoldSquatPose(true);
                    if (_stateTime >= minDuckTime && !_userStillLow)
                    {
                        HoldSquatPose(false);
                        SetCapsule(standHeight);
                        EnterState(PlayerState.Running);
                        Play(RunState, 0.25f);
                    }
                    break;

                case PlayerState.Hit:
                    if (_stateTime >= 0.8f)
                    {
                        EnterState(_running ? PlayerState.Running : PlayerState.Idle);
                        Play(_running ? RunState : IdleState, 0.2f);
                    }
                    break;

                case PlayerState.Running:
                    if (_landingTimer > 0f)
                    {
                        _landingTimer -= Time.deltaTime;
                        if (_landingTimer <= 0f) Play(RunState, 0.15f);
                    }
                    break;
            }
        }

        float _landingTimer;

        // Freeze the Squat clip at its lowest point while ducking.
        void HoldSquatPose(bool hold)
        {
            if (animator == null) return;
            if (!hold) { animator.speed = 1f; return; }
            var info = animator.GetCurrentAnimatorStateInfo(0);
            if (info.shortNameHash == SquatState && !animator.IsInTransition(0) && info.normalizedTime >= squatHoldPoint)
                animator.speed = 0f;
        }

        void EnterStateClean(PlayerState s)
        {
            if (animator != null) animator.speed = 1f;
            EnterState(s);
        }

        void EnterState(PlayerState s)
        {
            State = s;
            _stateTime = 0f;
        }

        void SetCapsule(float height)
        {
            if (_capsule == null) return;
            _capsule.height = height;
            _capsule.center = new Vector3(0, height * 0.5f, 0);
        }

        void Play(int stateHash, float fade)
        {
            if (animator == null || animator.runtimeAnimatorController == null) return;
            animator.CrossFadeInFixedTime(stateHash, fade);
        }
    }
}

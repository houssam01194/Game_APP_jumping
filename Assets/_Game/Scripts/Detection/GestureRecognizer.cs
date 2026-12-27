using System;
using UnityEngine;

namespace JumpingSquat
{
    /// <summary>Tracking status shown on the Preparation screen.</summary>
    public enum BodyStatus
    {
        NoBody,        // nobody in front of the camera
        PartialBody,   // somebody is there but hips/ankles are not clearly visible
        Calibrating,   // full body visible, user must stand still
        Ready          // calibrated, movements are recognised
    }

    /// <summary>
    /// Turns hip/ankle positions into exercise events (Squat, Jump, Rep).
    /// Pure C# (no MonoBehaviour, no MediaPipe) so it can be fed by the camera
    /// or by the keyboard fallback, and reused/tested independently.
    ///
    /// Based on Oumnia's SquatJumpDetector, with these changes:
    ///  - separate cooldowns for squat and jump (the shared one ignored the jump of a jumping squat)
    ///  - a Rep event = squat followed by a jump within RepWindow seconds
    ///  - automatic orientation: works whether the camera image is rotated or not
    ///  - thresholds relative to leg length, hysteresis, frame-rate independent smoothing
    ///  - status events for the UI
    /// </summary>
    public class GestureRecognizer
    {
        // ---- tuning (all relative to the user's leg length = hip-to-ankle distance) ----
        public float SquatEnter = 0.22f;      // hip drop to count as squatting
        public float SquatExit = 0.12f;       // hip drop under which the squat is finished
        public float JumpAnkleLift = 0.10f;   // ankles must rise this much
        public float JumpHipRise = 0.06f;     // and the hips this much
        public float JumpExit = 0.04f;
        public float SquatCooldown = 0.5f;
        public float JumpCooldown = 0.5f;
        public float RepWindow = 1.6f;        // max time between squat start and jump for one jumping squat
        public float RepAfterRise = 0.8f;     // ...or max time between leaving the squat and the jump
        public float CalibrationSeconds = 2f;
        public float StillnessLimit = 0.10f;  // allowed hip movement while calibrating
        public float SmoothingTime = 0.05f;   // seconds
        public float LostToHide = 0.8f;       // seconds without body -> status NoBody
        public float LostToRecalibrate = 3f;  // seconds without body -> recalibrate

        // ---- events (raised on the thread that calls Tick, i.e. Unity's main thread) ----
        public event Action OnSquat;
        public event Action OnSquatEnd;
        public event Action OnJump;
        public event Action OnRep;
        public event Action<BodyStatus> OnStatusChanged;

        public BodyStatus Status { get; private set; } = BodyStatus.NoBody;
        public bool IsSquatting { get; private set; }
        public bool IsJumping { get; private set; }
        public float CalibrationProgress => Mathf.Clamp01(_calTime / CalibrationSeconds);
        public int RepCount { get; private set; }

        // orientation of the image: which axis points "down" for the body
        int _axis = 1;      // 0 = x, 1 = y
        float _sign = 1f;   // +1: bigger value = lower

        bool _hasSmooth, _calibrated;
        float _sHip, _sAnkle;
        float _calTime, _sumHip, _sumAnkle, _minHip, _maxHip;
        int _calCount;
        float _baseHip, _baseAnkle, _leg;
        float _lostTime;
        float _squatCd, _jumpCd;
        float _lastSquatTime = -99f, _lastSquatEnd = -99f;
        bool _pendingRep;
        float _now;

        public void ResetCalibration()
        {
            bool wasTracking = _calibrated;
            _calibrated = false;
            _calTime = _sumHip = _sumAnkle = 0f;
            _calCount = 0;
            _hasSmooth = false;
            if (wasTracking)
            {
                if (IsSquatting) { IsSquatting = false; _lastSquatEnd = _now; OnSquatEnd?.Invoke(); }
                IsJumping = false;
            }
        }

        public void ResetReps()
        {
            RepCount = 0;
            _pendingRep = false;
        }

        /// <summary>Call every frame with the latest pose (or hasPose=false).</summary>
        public void Tick(float deltaTime, bool hasPose, bool fullBodyVisible, Vector2 hip, Vector2 ankle)
        {
            _now += deltaTime;
            _squatCd -= deltaTime;
            _jumpCd -= deltaTime;

            if (!hasPose || !fullBodyVisible)
            {
                _lostTime += deltaTime;
                if (_lostTime > LostToRecalibrate && (_calibrated || _calCount > 0)) ResetCalibration();
                if (_lostTime > LostToHide || !_calibrated)
                    SetStatus(hasPose ? BodyStatus.PartialBody : BodyStatus.NoBody);
                return;
            }
            _lostTime = 0f;

            if (!_calibrated) DetectOrientation(hip, ankle);
            float h = Project(hip);
            float a = Project(ankle);

            if (!_hasSmooth) { _sHip = h; _sAnkle = a; _hasSmooth = true; }
            else
            {
                float k = 1f - Mathf.Exp(-deltaTime / Mathf.Max(0.001f, SmoothingTime));
                _sHip = Mathf.Lerp(_sHip, h, k);
                _sAnkle = Mathf.Lerp(_sAnkle, a, k);
            }

            if (!_calibrated) { Calibrate(deltaTime); return; }

            SetStatus(BodyStatus.Ready);
            Recognize(deltaTime);
        }

        /// <summary>Keyboard / debug input: pretend the user squatted.</summary>
        public void SimulateSquat(bool down)
        {
            if (down && !IsSquatting)
            {
                IsSquatting = true;
                RaiseSquat();
            }
            else if (!down && IsSquatting)
            {
                IsSquatting = false;
                _lastSquatEnd = _now;
                OnSquatEnd?.Invoke();
            }
        }

        /// <summary>Keyboard / debug input: pretend the user jumped.</summary>
        public void SimulateJump()
        {
            RaiseJump();
        }

        // ------------------------------------------------------------------

        void DetectOrientation(Vector2 hip, Vector2 ankle)
        {
            Vector2 d = ankle - hip; // ankles are always "below" the hips when standing
            if (Mathf.Abs(d.y) >= Mathf.Abs(d.x)) { _axis = 1; _sign = Mathf.Sign(d.y); }
            else { _axis = 0; _sign = Mathf.Sign(d.x); }
        }

        float Project(Vector2 p) => _sign * (_axis == 0 ? p.x : p.y);

        void Calibrate(float dt)
        {
            SetStatus(BodyStatus.Calibrating);
            float hip = _sHip, ankle = _sAnkle;
            float leg = ankle - hip;
            if (leg < 0.05f) { ResetCalibration(); return; }

            if (_calCount == 0) _minHip = _maxHip = hip;
            _minHip = Mathf.Min(_minHip, hip);
            _maxHip = Mathf.Max(_maxHip, hip);
            if (_maxHip - _minHip > StillnessLimit * leg)
            {
                // moved: start again (keep smoothing)
                _calTime = _sumHip = _sumAnkle = 0f;
                _calCount = 0;
                return;
            }

            _calTime += dt;
            _sumHip += hip;
            _sumAnkle += ankle;
            _calCount++;

            if (_calTime >= CalibrationSeconds)
            {
                _baseHip = _sumHip / _calCount;
                _baseAnkle = _sumAnkle / _calCount;
                _leg = _baseAnkle - _baseHip;
                _calibrated = _leg > 0.05f;
                if (_calibrated)
                {
                    _squatCd = _jumpCd = 0.8f;
                    SetStatus(BodyStatus.Ready);
                }
                else ResetCalibration();
            }
        }

        void Recognize(float dt)
        {
            float hip = _sHip, ankle = _sAnkle;
            float drop = (hip - _baseHip) / _leg;       // > 0 when hips go down
            float hipRise = (_baseHip - hip) / _leg;    // > 0 when hips go up
            float lift = (_baseAnkle - ankle) / _leg;   // > 0 when feet leave the ground

            // --- squat (with hysteresis) ---
            if (!IsSquatting && drop > SquatEnter)
            {
                IsSquatting = true;
                if (_squatCd <= 0f) RaiseSquat();
            }
            else if (IsSquatting && drop < SquatExit)
            {
                IsSquatting = false;
                _lastSquatEnd = _now;
                OnSquatEnd?.Invoke();
            }

            // --- jump ---
            bool jumping = !IsSquatting && lift > JumpAnkleLift && hipRise > JumpHipRise;
            if (jumping && !IsJumping && _jumpCd <= 0f) RaiseJump();
            if (jumping) IsJumping = true;
            else if (lift < JumpExit) IsJumping = false;

            // --- follow slow drift while standing still ---
            if (Mathf.Abs(drop) < 0.05f && Mathf.Abs(lift) < 0.05f)
            {
                float k = 0.5f * dt;
                _baseHip = Mathf.Lerp(_baseHip, hip, k);
                _baseAnkle = Mathf.Lerp(_baseAnkle, ankle, k);
                float newLeg = _baseAnkle - _baseHip;
                if (newLeg > 0.05f) _leg = newLeg;
            }
        }

        void RaiseSquat()
        {
            _squatCd = SquatCooldown;
            _lastSquatTime = _now;
            _pendingRep = true;
            OnSquat?.Invoke();
        }

        void RaiseJump()
        {
            _jumpCd = JumpCooldown;
            IsJumping = true;
            OnJump?.Invoke();
            if (_pendingRep && (_now - _lastSquatTime <= RepWindow || _now - _lastSquatEnd <= RepAfterRise))
            {
                _pendingRep = false;
                RepCount++;
                OnRep?.Invoke();
            }
        }

        void SetStatus(BodyStatus s)
        {
            if (s == Status) return;
            Status = s;
            OnStatusChanged?.Invoke(s);
        }
    }
}

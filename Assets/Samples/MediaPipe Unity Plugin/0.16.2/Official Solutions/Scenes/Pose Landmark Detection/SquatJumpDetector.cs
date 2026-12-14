using System;
using Mediapipe.Tasks.Vision.PoseLandmarker;
using UnityEngine;

public class SquatJumpDetector : MonoBehaviour
{
    public static event Action OnSquat;
    public static event Action OnJump;

    const float SquatThreshold = 0.25f;
    const float JumpAnkleThreshold = 0.12f;
    const float JumpHipThreshold = 0.08f;
    const float CooldownSeconds = 0.6f;
    const float CalibrationSeconds = 2f;
    const float StillnessLimit = 0.03f;

    static volatile bool _hasPose;
    static volatile float _hipY;
    static volatile float _ankleY;

    float _sHip, _sAnkle;
    bool _hasSmooth;
    bool _calibrated;
    float _calTime, _sumHip, _sumAnkle, _minHip, _maxHip, _lostTime, _cooldown;
    int _count;
    float _baseHip, _baseAnkle, _leg;
    bool _isSquatting, _isJumping;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        new GameObject("SquatJumpDetector").AddComponent<SquatJumpDetector>();
    }

    public static void Feed(PoseLandmarkerResult result)
    {
        if (result.poseLandmarks == null || result.poseLandmarks.Count == 0)
        {
            _hasPose = false;
            return;
        }
        var lm = result.poseLandmarks[0].landmarks;
        if (lm.Count < 29)
        {
            _hasPose = false;
            return;
        }
        _hipY = (lm[23].y + lm[24].y) / 2f;
        _ankleY = (lm[27].y + lm[28].y) / 2f;
        _hasPose = true;
    }

    void ResetCalibration()
    {
        _calibrated = false;
        _calTime = _sumHip = _sumAnkle = 0f;
        _count = 0;
    }

    void Update()
    {
        if (!_hasPose)
        {
            _lostTime += Time.deltaTime;
            if (_lostTime > 1.5f)
            {
                ResetCalibration();
                _hasSmooth = false;
            }
            return;
        }
        _lostTime = 0f;

        if (!_hasSmooth)
        {
            _sHip = _hipY;
            _sAnkle = _ankleY;
            _hasSmooth = true;
        }
        else
        {
            _sHip = Mathf.Lerp(_sHip, _hipY, 0.35f);
            _sAnkle = Mathf.Lerp(_sAnkle, _ankleY, 0.35f);
        }
        float hip = _sHip, ankle = _sAnkle;

        if (!_calibrated)
        {
            if (_count == 0) _minHip = _maxHip = hip;
            _minHip = Mathf.Min(_minHip, hip);
            _maxHip = Mathf.Max(_maxHip, hip);
            if (_maxHip - _minHip > StillnessLimit)
            {
                ResetCalibration();   // you moved: start again
                return;
            }

            _calTime += Time.deltaTime;
            _sumHip += hip;
            _sumAnkle += ankle;
            _count++;
            if (_calTime >= CalibrationSeconds)
            {
                _baseHip = _sumHip / _count;
                _baseAnkle = _sumAnkle / _count;
                _leg = _baseAnkle - _baseHip;
                _calibrated = _leg > 0.05f;
                if (_calibrated)
                {
                    Debug.Log("Calibrated. Squat and jump now!");
                    _cooldown = 1f;
                }
                else ResetCalibration();
            }
            return;
        }

        _cooldown -= Time.deltaTime;
        float drop = (hip - _baseHip) / _leg;
        float hipRise = (_baseHip - hip) / _leg;
        float lift = (_baseAnkle - ankle) / _leg;

        bool squatting = drop > SquatThreshold;
        if (squatting && !_isSquatting && _cooldown <= 0f)
        {
            Debug.Log("SQUAT");
            OnSquat?.Invoke();
            _cooldown = CooldownSeconds;
        }
        _isSquatting = squatting;

        bool jumping = !squatting && lift > JumpAnkleThreshold && hipRise > JumpHipThreshold;
        if (jumping && !_isJumping && _cooldown <= 0f)
        {
            Debug.Log($"JUMP lift={lift:F2} hipRise={hipRise:F2} leg={_leg:F2}");
            OnJump?.Invoke();
            _cooldown = CooldownSeconds;
        }
        _isJumping = jumping;

        // Slowly follow small drifts while standing
        if (Mathf.Abs(drop) < 0.05f && Mathf.Abs(lift) < 0.05f)
        {
            _baseHip = Mathf.Lerp(_baseHip, hip, 0.5f * Time.deltaTime);
            _baseAnkle = Mathf.Lerp(_baseAnkle, ankle, 0.5f * Time.deltaTime);
            float newLeg = _baseAnkle - _baseHip;
            if (newLeg > 0.05f) _leg = newLeg;
        }
    }
}
using System;
using System.Collections;
using Mediapipe.Tasks.Vision.PoseLandmarker;
using Mediapipe.Unity;
using Mediapipe.Unity.Sample;
using Mediapipe.Unity.Sample.PoseLandmarkDetection;
using UnityEngine;
using UnityEngine.Rendering;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace JumpingSquat
{
    /// <summary>
    /// The ONLY class that talks to MediaPipe.
    /// Runs the BlazePose landmarker on the front camera (same pipeline as the plugin's
    /// PoseLandmarkerRunner sample, which Oumnia validated), extracts hips + ankles and
    /// forwards them to <see cref="GestureRecognizer"/>. Gameplay listens to the events below.
    /// Place on one GameObject in the scene; assign the Bootstrap prefab in the Inspector.
    /// </summary>
    public class PoseDetectionManager : VisionTaskApiRunner<PoseLandmarker>
    {
        public static PoseDetectionManager Instance { get; private set; }

        [Header("Model")]
        [SerializeField] ModelType model = ModelType.BlazePoseFull;
        [SerializeField] bool useGpuOnDevice = true;
        [SerializeField, Range(0f, 1f)] float minVisibility = 0.5f;

        [Header("Debug")]
        [Tooltip("S = squat (hold), Space = jump. Works in the Editor and in development builds.")]
        [SerializeField] bool keyboardFallback = true;

        public readonly GestureRecognizer Recognizer = new GestureRecognizer();

        // Re-exposed events (main thread)
        public event Action OnSquat { add => Recognizer.OnSquat += value; remove => Recognizer.OnSquat -= value; }
        public event Action OnSquatEnd { add => Recognizer.OnSquatEnd += value; remove => Recognizer.OnSquatEnd -= value; }
        public event Action OnJump { add => Recognizer.OnJump += value; remove => Recognizer.OnJump -= value; }
        public event Action OnRep { add => Recognizer.OnRep += value; remove => Recognizer.OnRep -= value; }
        public event Action<BodyStatus> OnStatusChanged { add => Recognizer.OnStatusChanged += value; remove => Recognizer.OnStatusChanged -= value; }

        /// <summary>Camera image currently used (for the preview). Null until the camera starts.</summary>
        public Texture CameraTexture { get; private set; }
        public bool CameraRunning { get; private set; }
        public string CameraError { get; private set; }
        public int CameraRotation { get; private set; }   // degrees, as reported by the device
        public bool CameraFrontFacing { get; private set; }
        public bool CameraVerticallyFlipped { get; private set; }

        // Latest pose, written by MediaPipe's thread, read on the main thread.
        readonly object _lock = new object();
        bool _newPose, _hasPose, _fullBody;
        Vector2 _hip, _ankle;

        Mediapipe.Unity.Experimental.TextureFramePool _pool;
        readonly PoseLandmarkDetectionConfig _config = new PoseLandmarkDetectionConfig();

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public override void Stop()
        {
            base.Stop();
            _pool?.Dispose();
            _pool = null;
            CameraRunning = false;
        }

        protected override IEnumerator Run()
        {
            _config.Model = model;
            _config.RunningMode = Mediapipe.Tasks.Vision.Core.RunningMode.LIVE_STREAM;
            _config.NumPoses = 1;
#if !UNITY_EDITOR
            if (!useGpuOnDevice) _config.Delegate = Mediapipe.Tasks.Core.BaseOptions.Delegate.CPU;
#endif
            // 1. Camera permission (iOS shows the system dialog here)
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
                yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
            {
                CameraError = "Camera access denied. Allow it in Settings > Privacy > Camera.";
                yield break;
            }

            // 2. Prefer the front (selfie) camera
            var imageSource = ImageSourceProvider.ImageSource;
            var devices = WebCamTexture.devices;
            if (devices.Length == 0)
            {
                CameraError = "No camera found. Keyboard controls: S = squat, Space = jump.";
                yield break;
            }
            int front = Array.FindIndex(devices, d => d.isFrontFacing);
            imageSource.SelectSource(front >= 0 ? front : 0);

            // 3. Model
            yield return AssetLoader.PrepareAssetAsync(_config.ModelPath);
            var options = _config.GetPoseLandmarkerOptions(OnPoseResult);
            try
            {
                taskApi = PoseLandmarker.CreateFromOptions(options, GpuManager.GpuResources);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PoseDetection] GPU landmarker failed ({e.Message}), retrying on CPU");
                _config.Delegate = Mediapipe.Tasks.Core.BaseOptions.Delegate.CPU;
                options = _config.GetPoseLandmarkerOptions(OnPoseResult);
                taskApi = PoseLandmarker.CreateFromOptions(options, GpuManager.GpuResources);
            }

            // 4. Start camera
            yield return imageSource.Play();
            if (!imageSource.isPrepared)
            {
                CameraError = "Could not start the camera.";
                yield break;
            }

            CameraTexture = imageSource.GetCurrentTexture();
            CameraRotation = (int)imageSource.rotation;
            CameraFrontFacing = imageSource.isFrontFacing;
            CameraVerticallyFlipped = imageSource.isVerticallyFlipped;
            CameraRunning = true;
            CameraError = null;

            _pool = new Mediapipe.Unity.Experimental.TextureFramePool(
                imageSource.textureWidth, imageSource.textureHeight, TextureFormat.RGBA32, 10);

            var xform = imageSource.GetTransformationOptions();
            // Rotation stays 0 (plugin issue #1196); GestureRecognizer auto-detects orientation.
            var processing = new Mediapipe.Tasks.Vision.Core.ImageProcessingOptions(rotationDegrees: 0);

            AsyncGPUReadbackRequest req = default;
            var waitReq = new WaitUntil(() => req.done);

            while (true)
            {
                if (isPaused) yield return new WaitWhile(() => isPaused);

                if (!_pool.TryGetTextureFrame(out var frame))
                {
                    yield return new WaitForEndOfFrame();
                    continue;
                }

                req = frame.ReadTextureAsync(imageSource.GetCurrentTexture(),
                    xform.flipHorizontally, xform.flipVertically);
                yield return waitReq;
                if (req.hasError)
                {
                    frame.Release();
                    continue;
                }

                var image = frame.BuildCPUImage();
                frame.Release();
                taskApi.DetectAsync(image, GetCurrentTimestampMillisec(), processing);
            }
        }

        // Called on MediaPipe's thread: keep it tiny.
        void OnPoseResult(PoseLandmarkerResult result, Mediapipe.Image image, long timestamp)
        {
            bool has = result.poseLandmarks != null && result.poseLandmarks.Count > 0
                       && result.poseLandmarks[0].landmarks != null
                       && result.poseLandmarks[0].landmarks.Count >= 29;
            Vector2 hip = default, ankle = default;
            bool full = false;
            if (has)
            {
                var lm = result.poseLandmarks[0].landmarks;
                hip = new Vector2((lm[23].x + lm[24].x) * 0.5f, (lm[23].y + lm[24].y) * 0.5f);
                ankle = new Vector2((lm[27].x + lm[28].x) * 0.5f, (lm[27].y + lm[28].y) * 0.5f);
                full = Visible(lm[23]) && Visible(lm[24]) && (Visible(lm[27]) || Visible(lm[28]));
            }
            lock (_lock)
            {
                _hasPose = has;
                _fullBody = full;
                _hip = hip;
                _ankle = ankle;
                _newPose = true;
            }
        }

        bool Visible(Mediapipe.Tasks.Components.Containers.NormalizedLandmark l)
            => (l.visibility ?? 1f) >= minVisibility;

        void Update()
        {
            bool has, full;
            Vector2 hip, ankle;
            lock (_lock)
            {
                has = _hasPose; full = _fullBody; hip = _hip; ankle = _ankle;
                _newPose = false;
            }

            if (CameraRunning)
                Recognizer.Tick(Time.deltaTime, has, full, hip, ankle);

            if (keyboardFallback && (Application.isEditor || Debug.isDebugBuild))
                ReadKeyboard();
        }

        void ReadKeyboard()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.sKey.wasPressedThisFrame) Recognizer.SimulateSquat(true);
            if (kb.sKey.wasReleasedThisFrame) Recognizer.SimulateSquat(false);
            if (kb.spaceKey.wasPressedThisFrame) Recognizer.SimulateJump();
#else
            if (Input.GetKeyDown(KeyCode.S)) Recognizer.SimulateSquat(true);
            if (Input.GetKeyUp(KeyCode.S)) Recognizer.SimulateSquat(false);
            if (Input.GetKeyDown(KeyCode.Space)) Recognizer.SimulateJump();
#endif
        }

        /// <summary>True when the player can start (calibrated, or keyboard mode without camera).</summary>
        public bool IsReadyToPlay =>
            Recognizer.Status == BodyStatus.Ready ||
            (keyboardFallback && Application.isEditor) ||
            (!CameraRunning && keyboardFallback && Debug.isDebugBuild);
    }
}

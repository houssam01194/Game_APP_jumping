using UnityEngine;

namespace JumpingSquat
{
    /// <summary>
    /// Sound effects. The art folder has no audio files yet, so short tones are generated
    /// in code. To use real sounds later, assign clips in the Inspector (they take priority).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class AudioManager : MonoBehaviour
    {
        [SerializeField] AudioClip repClip, clearClip, hitClip, countdownClip, goClip, finishClip, clickClip;
        [SerializeField, Range(0f, 1f)] float volume = 0.6f;

        public bool Muted
        {
            get => PlayerPrefs.GetInt("muted", 0) == 1;
            set { PlayerPrefs.SetInt("muted", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        AudioSource _src;
        GameManager _gm;
        int _lastCount = -1;

        void Awake()
        {
            _src = GetComponent<AudioSource>();
            _src.playOnAwake = false;
            _src.ignoreListenerPause = true;
            if (repClip == null) repClip = Tone("rep", new[] { 660f, 990f }, 0.09f);
            if (clearClip == null) clearClip = Tone("clear", new[] { 880f }, 0.07f);
            if (hitClip == null) hitClip = Tone("hit", new[] { 180f, 120f }, 0.16f, square: true);
            if (countdownClip == null) countdownClip = Tone("count", new[] { 520f }, 0.12f);
            if (goClip == null) goClip = Tone("go", new[] { 1040f }, 0.25f);
            if (finishClip == null) finishClip = Tone("finish", new[] { 523f, 659f, 784f, 1046f }, 0.12f);
            if (clickClip == null) clickClip = Tone("click", new[] { 1400f }, 0.03f);
        }

        void Start()
        {
            _gm = GameManager.Instance;
            if (_gm == null) return;
            _gm.OnRepCounted += () => Play(repClip);
            _gm.OnObstacleCleared += () => Play(clearClip);
            _gm.OnObstacleHit += () => Play(hitClip);
            _gm.OnStateChanged += s =>
            {
                if (s == GameState.Playing && _lastCount >= 0) { Play(goClip); _lastCount = -1; }
                if (s == GameState.Results) Play(finishClip);
            };
        }

        void Update()
        {
            if (_gm == null || _gm.State != GameState.Countdown) return;
            int c = Mathf.CeilToInt(_gm.CountdownLeft);
            if (c != _lastCount && c > 0) { _lastCount = c; Play(countdownClip); }
        }

        public void Click() => Play(clickClip);

        public void Play(AudioClip clip)
        {
            if (clip == null || Muted) return;
            _src.PlayOneShot(clip, volume);
        }

        static AudioClip Tone(string name, float[] notes, float noteLength, bool square = false)
        {
            const int rate = 44100;
            int per = Mathf.CeilToInt(rate * noteLength);
            var data = new float[per * notes.Length];
            for (int n = 0; n < notes.Length; n++)
                for (int i = 0; i < per; i++)
                {
                    float t = (float)i / rate;
                    float env = Mathf.Min(1f, i / (rate * 0.005f)) * (1f - (float)i / per);
                    float s = Mathf.Sin(2f * Mathf.PI * notes[n] * t);
                    if (square) s = Mathf.Sign(s) * 0.6f;
                    data[n * per + i] = s * env * 0.5f;
                }
            var clip = AudioClip.Create(name, data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace JumpingSquat
{
    /// <summary>
    /// Endless street: the player stays at z = 0 and the world moves towards -Z.
    /// Recycles road + sidewalk/building segments (10 m, Maroua's modular kit)
    /// and spawns/recycles obstacles from small pools.
    /// </summary>
    public class EnvironmentController : MonoBehaviour
    {
        [System.Serializable]
        public class ObstacleEntry
        {
            public GameObject prefab;
            [Range(0, 10)] public float weight = 1f;
        }

        [Header("Street segments (10 m long, origin centred)")]
        [SerializeField] GameObject[] roadPrefabs;
        [SerializeField] GameObject[] leftSidePrefabs;
        [SerializeField] GameObject[] rightSidePrefabs;
        [SerializeField] float segmentLength = 10f;
        [SerializeField] int segmentCount = 10;
        [SerializeField] float recycleBehindZ = -20f;

        [Header("Obstacles")]
        [SerializeField] ObstacleEntry[] obstacles;
        [SerializeField] float spawnZ = 60f;
        [SerializeField] float firstObstacleDelay = 3f;    // seconds after start
        [SerializeField] Vector2 gapSeconds = new Vector2(3.0f, 4.5f);

        [Header("Speed (m/s)")]
        [SerializeField] float startSpeed = 6f;
        [SerializeField] float maxSpeed = 8f;
        [SerializeField] float speedGainPerMinute = 1.5f;

        [Header("References")]
        [SerializeField] CollisionController collision;

        public float Speed { get; private set; }
        public bool Moving { get; private set; }

        readonly List<Transform> _segments = new List<Transform>();
        readonly List<Obstacle> _active = new List<Obstacle>();
        readonly Dictionary<GameObject, Stack<Obstacle>> _pool = new Dictionary<GameObject, Stack<Obstacle>>();
        readonly Dictionary<Obstacle, GameObject> _origin = new Dictionary<Obstacle, GameObject>();
        float _distToNext, _runTime;
        Transform _obstacleRoot;

        void Awake()
        {
            BuildStreet();
            _obstacleRoot = new GameObject("Obstacles").transform;
            _obstacleRoot.SetParent(transform, false);
        }

        void BuildStreet()
        {
            for (int i = 0; i < segmentCount; i++)
            {
                var seg = new GameObject($"Segment_{i}").transform;
                seg.SetParent(transform, false);
                seg.localPosition = new Vector3(0, 0, recycleBehindZ + segmentLength * 0.5f + i * segmentLength);
                Spawn(Pick(roadPrefabs, i), seg);
                Spawn(Pick(leftSidePrefabs, i), seg);
                Spawn(Pick(rightSidePrefabs, i), seg);
                _segments.Add(seg);
            }
        }

        static GameObject Pick(GameObject[] list, int i)
        {
            if (list == null || list.Length == 0) return null;
            // mostly the plain variant, sometimes another one
            return (i % 4 == 3 && list.Length > 1) ? list[Random.Range(1, list.Length)] : list[0];
        }

        static void Spawn(GameObject prefab, Transform parent)
        {
            if (prefab == null) return;
            var go = Instantiate(prefab, parent);
            go.transform.localPosition = Vector3.zero;
        }

        // ---------------- control (GameManager) ----------------

        public void ResetRun()
        {
            for (int i = _active.Count - 1; i >= 0; i--) Despawn(_active[i]);
            _active.Clear();
            _runTime = 0f;
            Speed = startSpeed;
            _distToNext = startSpeed * firstObstacleDelay;
        }

        public void SetMoving(bool moving) => Moving = moving;

        // ---------------- queries (Player / HUD) ----------------

        /// <summary>Nearest obstacle ahead of the player that is not yet resolved.</summary>
        public Obstacle NextObstacle(out float distance)
        {
            Obstacle best = null;
            distance = float.MaxValue;
            foreach (var o in _active)
            {
                if (o.resolved) continue;
                float z = o.transform.position.z;
                if (z > -0.5f && z < distance) { distance = z; best = o; }
            }
            return best;
        }

        public bool NextObstacleWithin(float maxDistance, ObstacleAction action)
        {
            var o = NextObstacle(out float d);
            return o != null && o.requiredAction == action && d <= maxDistance;
        }

        // ---------------- update ----------------

        void Update()
        {
            if (!Moving) return;
            float dt = Time.deltaTime;
            _runTime += dt;
            Speed = Mathf.Min(maxSpeed, startSpeed + speedGainPerMinute * _runTime / 60f);
            float dz = Speed * dt;

            // street
            float maxZ = float.MinValue;
            foreach (var s in _segments) maxZ = Mathf.Max(maxZ, s.localPosition.z);
            foreach (var s in _segments)
            {
                var p = s.localPosition;
                p.z -= dz;
                if (p.z < recycleBehindZ) { p.z = maxZ + segmentLength - dz; maxZ = p.z; }
                s.localPosition = p;
            }

            // obstacles
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var o = _active[i];
                var p = o.transform.position;
                p.z -= dz;
                o.transform.position = p;

                // fallback judge if the trigger was missed (e.g. very low frame rate)
                if (!o.resolved && p.z < -0.6f && collision != null) collision.Resolve(o);
                if (p.z < recycleBehindZ) { Despawn(o); _active.RemoveAt(i); }
            }

            _distToNext -= dz;
            if (_distToNext <= 0f)
            {
                SpawnObstacle();
                _distToNext = Speed * Random.Range(gapSeconds.x, gapSeconds.y);
            }
        }

        void SpawnObstacle()
        {
            if (obstacles == null || obstacles.Length == 0) return;
            float total = 0f;
            foreach (var e in obstacles) total += e.prefab != null ? e.weight : 0f;
            if (total <= 0f) return;
            float r = Random.value * total;
            GameObject prefab = null;
            foreach (var e in obstacles)
            {
                if (e.prefab == null) continue;
                r -= e.weight;
                if (r <= 0f) { prefab = e.prefab; break; }
            }
            if (prefab == null) return;

            if (!_pool.TryGetValue(prefab, out var stack)) _pool[prefab] = stack = new Stack<Obstacle>();
            Obstacle o;
            if (stack.Count > 0) { o = stack.Pop(); o.gameObject.SetActive(true); }
            else
            {
                o = Instantiate(prefab, _obstacleRoot).GetComponent<Obstacle>();
                _origin[o] = prefab;
            }
            o.ResetState();
            o.transform.position = new Vector3(0, 0, spawnZ);
            _active.Add(o);
        }

        void Despawn(Obstacle o)
        {
            o.gameObject.SetActive(false);
            if (_origin.TryGetValue(o, out var prefab)) _pool[prefab].Push(o);
        }
    }
}

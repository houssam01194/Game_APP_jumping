using System;
using UnityEngine;

namespace JumpingSquat
{
    /// <summary>
    /// Decides what happens when the player meets an obstacle.
    /// The rule is action-based (not mesh-based) so the game is fair for a real body:
    ///   Jump obstacle  -> cleared if the player is in the air
    ///   Squat obstacle -> cleared if the player is ducking
    /// Each obstacle is resolved only once (no duplicate events).
    /// Attach to the Player (needs a kinematic Rigidbody + CapsuleCollider).
    /// </summary>
    [RequireComponent(typeof(PlayerController))]
    public class CollisionController : MonoBehaviour
    {
        public event Action<Obstacle> OnObstacleHit;
        public event Action<Obstacle> OnObstacleCleared;

        PlayerController _player;
        bool _active;

        void Awake() => _player = GetComponent<PlayerController>();

        public void SetActive(bool active) => _active = active;

        void OnTriggerEnter(Collider other)
        {
            if (!_active) return;
            var obstacle = other.GetComponentInParent<Obstacle>();
            if (obstacle != null) Resolve(obstacle);
        }

        /// <summary>Judge an obstacle reaching the player (trigger, or fallback from EnvironmentController).</summary>
        public void Resolve(Obstacle obstacle)
        {
            if (!_active || obstacle.resolved) return;
            obstacle.resolved = true;

            bool ok = obstacle.requiredAction == ObstacleAction.Jump ? _player.IsAirborne : _player.IsDucking;
            if (ok || _player.IsInvulnerable)
            {
                OnObstacleCleared?.Invoke(obstacle);
            }
            else
            {
                obstacle.wasHit = true;
                _player.OnHit();
                OnObstacleHit?.Invoke(obstacle);
            }
        }
    }
}

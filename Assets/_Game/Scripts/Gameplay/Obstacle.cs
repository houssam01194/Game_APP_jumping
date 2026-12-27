using UnityEngine;

namespace JumpingSquat
{
    public enum ObstacleAction { Jump, Squat }

    /// <summary>
    /// Put on every obstacle prefab (with a trigger collider).
    /// Rock / cone -> Jump. Squat barrier -> Squat.
    /// </summary>
    public class Obstacle : MonoBehaviour
    {
        public ObstacleAction requiredAction = ObstacleAction.Jump;

        [HideInInspector] public bool resolved;   // hit or cleared already
        [HideInInspector] public bool wasHit;
        [HideInInspector] public bool passed;     // went behind the player

        public void ResetState()
        {
            resolved = wasHit = passed = false;
        }
    }
}

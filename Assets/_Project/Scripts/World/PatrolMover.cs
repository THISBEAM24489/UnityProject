using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Test-only walker: moves back and forth through world-space waypoints and faces its
    /// direction of travel. Used for dummy enemies until real AI arrives (M3).
    /// </summary>
    public class PatrolMover : MonoBehaviour
    {
        public Vector3[] waypoints;
        public float speed = 1.4f;
        public float pause = 1f;
        [Tooltip("Seconds between footstep noises while walking.")]
        public float stepInterval = 0.55f;
        [Tooltip("How far away footsteps can be heard.")]
        public float stepNoiseRadius = 7f;

        float _stepTimer;

        int _index;
        int _dir = 1;
        float _wait;

        void Update()
        {
            if (waypoints == null || waypoints.Length < 2) return;
            if (_wait > 0f) { _wait -= Time.deltaTime; return; }

            Vector3 target = waypoints[_index];
            Vector3 to = target - transform.position; to.y = 0f;
            if (to.magnitude < 0.05f)
            {
                if (_index + _dir >= waypoints.Length || _index + _dir < 0) _dir = -_dir;
                _index += _dir;
                _wait = pause;
                return;
            }
            _stepTimer -= Time.deltaTime;
            if (_stepTimer <= 0f) { _stepTimer = stepInterval; Noise.Emit(transform.position, stepNoiseRadius, transform); }
            Vector3 step = Vector3.ClampMagnitude(to, speed * Time.deltaTime);
            transform.position += step;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to.normalized), 8f * Time.deltaTime);
        }
    }
}

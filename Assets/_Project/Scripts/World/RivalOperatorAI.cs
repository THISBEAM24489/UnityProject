using UnityEngine;
using UnityEngine.AI;

namespace Survival.World
{
    /// <summary>
    /// Rival operator (enemy PMC), first pass: roams only. Walks between waypoints (or random NavMesh points
    /// around its start), stands a few seconds, sometimes jogs. No player detection or combat yet.
    /// Root motion, like the zombies and the player: the NavMeshAgent only plans the path (updatePosition
    /// off); the rifle idle / walk / run clips move the root, forwarded by RivalOperatorAnimator.OnAnimatorMove
    /// and kept on the NavMesh through agent.nextPosition.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class RivalOperatorAI : MonoBehaviour
    {
        [Header("Roam")]
        [Tooltip("World-space points it walks between in random order. Empty = random points around its start.")]
        public Vector3[] waypoints;
        [Tooltip("Radius for random roaming when there are no waypoints.")]
        public float roamRadius = 6f;
        [Tooltip("Seconds it stands at each stop (min, max).")]
        public Vector2 pause = new Vector2(2f, 6f);
        [Tooltip("Walking speed (m/s).")]
        public float walkSpeed = 1.3f;
        [Tooltip("Jogging speed (m/s), used now and then for a longer move.")]
        public float jogSpeed = 3f;
        [Tooltip("Chance a move is jogged instead of walked.")]
        [Range(0f, 1f)] public float jogChance = 0.15f;
        public float turnSpeed = 240f;

        [Header("Animation")]
        [Tooltip("Root speed of the rifle walk clip at playback 1 (m/s). Set from the clip by the setup.")]
        public float walkClipSpeed = 1.77f;
        [Tooltip("Root speed of the rifle run clip at playback 1 (m/s). Set from the clip by the setup.")]
        public float runClipSpeed = 4.32f;

        [Header("Noise")]
        public float stepInterval = 0.55f;
        public float stepNoiseRadius = 6f;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int MoveRateId = Animator.StringToHash("MoveRate");

        NavMeshAgent _agent;
        Animator _anim;
        Vector3 _home;
        float _wait, _stepTimer, _speed, _cruise;
        bool _moving;
        int _lastWp = -1;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.updateRotation = false;
            _agent.updatePosition = false;
            _agent.autoBraking = true;
            _anim = GetComponentInChildren<Animator>();
            if (_anim)
            {
                _anim.applyRootMotion = false; // RivalOperatorAnimator forwards the root motion to ApplyRootMotion
                var fwd = _anim.GetComponent<RivalOperatorAnimator>();
                if (!fwd) fwd = _anim.gameObject.AddComponent<RivalOperatorAnimator>();
                fwd.ai = this;
            }
            _home = transform.position;
        }

        void Start()
        {
            if (NavMesh.SamplePosition(transform.position, out var hit, 2f, NavMesh.AllAreas))
            {
                _agent.Warp(hit.position);
                transform.position = hit.position;
            }
            _wait = Random.Range(0.5f, pause.y);
        }

        bool OnMesh => _agent.isActiveAndEnabled && _agent.isOnNavMesh;

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || !OnMesh) return;

            if (_moving)
            {
                if (!_agent.pathPending && (_agent.remainingDistance <= _agent.stoppingDistance + 0.05f || _agent.pathStatus == NavMeshPathStatus.PathInvalid))
                {
                    _moving = false;
                    _agent.ResetPath();
                    _wait = Random.Range(pause.x, pause.y);
                }
            }
            else if ((_wait -= dt) <= 0f)
            {
                _cruise = Random.value < jogChance ? jogSpeed : walkSpeed;
                _moving = _agent.SetDestination(NextPoint());
                if (!_moving) _wait = 1f;
            }

            // Face the way it walks (turn on the spot first, then go).
            Vector3 dir = _moving ? _agent.steeringTarget - transform.position : Vector3.zero; dir.y = 0f;
            float align = 1f;
            if (dir.sqrMagnitude > 0.0025f)
            {
                var target = Quaternion.LookRotation(dir.normalized, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * dt);
                align = Mathf.Clamp01(Vector3.Dot(transform.forward, dir.normalized));
            }
            // Root speed asked of the animation: turn first, then go; ease off on the last metre so it stops on the spot.
            float want = 0f;
            if (_moving)
            {
                float left = _agent.pathPending ? 9f : _agent.remainingDistance;
                want = _cruise * align * align * (Mathf.Clamp01(left / 1f) * 0.7f + 0.3f);
                _agent.speed = Mathf.Max(0.1f, _cruise);
            }
            _speed = Mathf.MoveTowards(_speed, want, 4f * dt);

            Animate(dt);
        }

        /// <summary>Moves the root by the clips' horizontal root motion, kept on the NavMesh. From RivalOperatorAnimator.</summary>
        public void ApplyRootMotion(Vector3 delta, float dt)
        {
            delta.y = 0f;
            Vector3 pos = transform.position + delta;
            if (OnMesh)
            {
                _agent.nextPosition = pos; // the agent slides it along the NavMesh (walls, edges)
                pos = _agent.nextPosition;
                if (dt > 0f) _agent.velocity = delta / dt;
            }
            transform.position = pos;
        }

        void Animate(float dt)
        {
            if (!_anim) return;
            // Speed picks the blend (idle 0, walk at walkClipSpeed, run at runClipSpeed, m/s at playback 1);
            // MoveRate slows the walk for speeds under it. Root motion then gives exactly that ground speed.
            float rate = _speed < 0.05f ? 1f : _speed < walkClipSpeed ? Mathf.Max(0.5f, _speed / walkClipSpeed) : 1f;
            float blend = _speed < 0.05f ? 0f : _speed / rate;
            _anim.SetFloat(SpeedId, blend, 0.1f, dt);
            _anim.SetFloat(MoveRateId, rate);

            _stepTimer -= dt;
            if (_speed > 0.3f && _stepTimer <= 0f)
            {
                _stepTimer = _speed > 2.2f ? stepInterval * 0.6f : stepInterval;
                Noise.Emit(transform.position, stepNoiseRadius, transform);
            }
        }

        Vector3 NextPoint()
        {
            if (waypoints != null && waypoints.Length > 0)
            {
                int i = Random.Range(0, waypoints.Length);
                if (waypoints.Length > 1 && i == _lastWp) i = (i + 1) % waypoints.Length;
                _lastWp = i;
                return waypoints[i];
            }
            for (int i = 0; i < 10; i++)
            {
                var c = Random.insideUnitCircle * roamRadius;
                var p = _home + new Vector3(c.x, 0f, c.y);
                if (NavMesh.SamplePosition(p, out var hit, 1f, NavMesh.AllAreas)
                    && (hit.position - transform.position).sqrMagnitude > 2.25f) return hit.position;
            }
            return _home;
        }
    }
}

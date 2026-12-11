using System;
using Survival.Player;
using UnityEngine;
using UnityEngine.AI;

namespace Survival.World
{
    /// <summary>
    /// Zombie brain on the enemy root. A NavMeshAgent plans the path (it does not move the root: updatePosition
    /// and updateRotation are off); the Mixamo clips' root motion moves the zombie, forwarded here by
    /// ZombieAnimator.OnAnimatorMove, and the agent is kept in step through nextPosition.
    /// States: Wander (waypoints) - Investigate (a noise) - Alert (transition + scream) - Chase (run) -
    /// Attack - Search (last known position) - Hit - Dead.
    /// Senses: sight (range, cone, walls block), hearing (Noise events, and the player's own movement:
    /// sprinting carries furthest, crouching barely at all).
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class ZombieAI : MonoBehaviour
    {
        public enum State { Wander, Investigate, Alert, Chase, Search, Attack, Hit, Dead }

        [Header("Wander")]
        [Tooltip("World-space points the zombie shambles between. Empty = it wanders around its start point.")]
        public Vector3[] waypoints;
        [Tooltip("Seconds it stands at a waypoint (min, max).")]
        public Vector2 waypointPause = new Vector2(2f, 5f);
        [Tooltip("Radius for random wandering when there are no waypoints.")]
        public float wanderRadius = 4f;

        [Header("Sight")]
        public float sightRange = 9f;
        [Tooltip("Sight range once it is hunting.")]
        public float huntSightRange = 15f;
        [Tooltip("Field of view in degrees while calm (hunting: twice as wide).")]
        public float sightAngle = 110f;
        [Tooltip("Inside this distance it senses the player in any direction.")]
        public float closeSenseRadius = 1.5f;
        [Tooltip("Height of the eyes above the feet.")]
        public float eyeHeight = 1.55f;
        [Tooltip("Layers that block sight (zombies sit on Ignore Raycast).")]
        public LayerMask sightBlockers = ~(1 << 2);

        [Header("Hearing (player movement)")]
        public float hearSprint = 7f;
        public float hearWalk = 3f;
        public float hearCrouch = 1f;

        [Header("Hunting")]
        [Tooltip("Seconds out of sight before it stops chasing and searches the last known position.")]
        public float loseTargetTime = 3f;
        [Tooltip("Seconds it searches before going back to wandering.")]
        public float searchTime = 6f;
        [Tooltip("Seconds it looks around after reaching a noise.")]
        public float investigateTime = 4f;

        [Header("Attack")]
        public float attackRange = 1.3f;
        [Tooltip("Damage of each attack: swipe, punch, headbutt.")]
        public int[] attackDamage = { 15, 20, 25 };
        [Tooltip("Seconds into each attack when the blow lands (from the clips' fastest hand / head movement).")]
        public float[] attackHitTimes = { 1.0f, 1.2f, 1.3f };
        public float attackCooldown = 1f;

        [Header("Headbutt grab")]
        [Tooltip("The headbutt grabs the player: input locked, held in front of the zombie until the headbutt ends.")]
        public bool headbuttGrabs = true;
        [Tooltip("Largest distance at which the headbutt catches the player.")]
        public float grabRange = 1.4f;
        [Tooltip("Seconds into the headbutt when the hands close on the player.")]
        public float grabStart = 0.35f;
        [Tooltip("Seconds into the headbutt when the player is let go.")]
        public float grabRelease = 2.1f;

        [Header("Movement (root motion)")]
        [Tooltip("Root speed of the walk clip at playback 1 (m/s). Set from the clip by the setup.")]
        public float walkAnimSpeed = 0.26f;
        [Tooltip("Root speed of the run clip at playback 1 (m/s). Set from the clip by the setup.")]
        public float runAnimSpeed = 2.87f;
        [Tooltip("Playback rate of the walk (the Mixamo zombie walk is very slow).")]
        public float walkRate = 1.6f;
        [Tooltip("Playback rate of the run.")]
        public float runRate = 1f;
        public float turnSpeed = 120f;
        public float chaseTurnSpeed = 300f;
        [Tooltip("Seconds between footstep noises (fog ripples) while moving.")]
        public float stepInterval = 0.8f;
        public float stepNoiseRadius = 6f;

        [Header("Health")]
        public int health = 3;

        public State Current { get; private set; }
        /// <summary>Raised when an attack connects. Hook player damage here once the player has health.</summary>
        public event Action<ZombieAI> AttackLanded;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int MoveRateId = Animator.StringToHash("MoveRate");
        static readonly int HuntingId = Animator.StringToHash("Hunting");
        static readonly int InvestigatingId = Animator.StringToHash("Investigating");
        static readonly int AlertId = Animator.StringToHash("Alert");
        static readonly int AttackId = Animator.StringToHash("Attack");
        static readonly int AttackIndexId = Animator.StringToHash("AttackIndex");
        static readonly int HitId = Animator.StringToHash("Hit");
        static readonly int HitIndexId = Animator.StringToHash("HitIndex");
        static readonly int DieId = Animator.StringToHash("Die");
        static readonly int DeathIndexId = Animator.StringToHash("DeathIndex");
        static readonly int HuntTag = Animator.StringToHash("Hunt");

        NavMeshAgent _agent;
        Animator _anim;
        Transform _player;
        IsoPlayerController _pc;
        PlayerHealth _health;
        int _attack;
        bool _grabbing;
        Vector3 _home, _lastKnown, _goal;
        float _stateTime, _lastSeen = -99f, _nextAttack, _pause, _stepTimer, _hearTimer, _speed;
        int _wp, _wpDir = 1;
        bool _alerted, _landed, _hasGoal;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.updatePosition = false;
            _agent.updateRotation = false;
            _agent.autoBraking = true;
            _anim = GetComponentInChildren<Animator>();
            _home = transform.position;
            // The old test walker: its waypoints become the wander route.
            var patrol = GetComponent<PatrolMover>();
            if (patrol)
            {
                if ((waypoints == null || waypoints.Length == 0) && patrol.waypoints != null) waypoints = patrol.waypoints;
                patrol.enabled = false;
            }
        }

        void OnEnable() => Noise.EmittedKind += OnNoise;
        void OnDisable() => Noise.EmittedKind -= OnNoise;

        void Start()
        {
            _pc = FindFirstObjectByType<IsoPlayerController>();
            _player = _pc ? _pc.transform : null;
            _health = _pc ? _pc.GetComponent<PlayerHealth>() : null;
            if (NavMesh.SamplePosition(transform.position, out var hit, 2f, NavMesh.AllAreas))
            {
                _agent.Warp(hit.position);
                transform.position = hit.position;
            }
            Enter(State.Wander);
        }

        bool OnMesh => _agent.isActiveAndEnabled && _agent.isOnNavMesh;

        bool Arrived => _hasGoal && OnMesh && !_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.15f;

        void GoTo(Vector3 p)
        {
            _goal = p;
            _hasGoal = OnMesh && _agent.SetDestination(p);
        }

        void Stop()
        {
            _hasGoal = false;
            if (OnMesh) _agent.ResetPath();
        }

        bool Hunting => Current == State.Alert || Current == State.Chase || Current == State.Search || Current == State.Attack || Current == State.Hit;

        void Enter(State s)
        {
            if (_grabbing && s != State.Attack) ReleaseGrab();
            Current = s;
            _stateTime = 0f;
            if (!_anim) return;
            switch (s)
            {
                case State.Wander:
                    _anim.SetBool(HuntingId, false);
                    _anim.SetBool(InvestigatingId, false);
                    _pause = 0f;
                    Stop();
                    break;
                case State.Investigate:
                    _anim.SetBool(InvestigatingId, true);
                    break;
                case State.Alert:
                    Stop();
                    _anim.SetBool(InvestigatingId, false);
                    if (!_alerted) _anim.SetTrigger(AlertId); // first sighting: rise and scream
                    _anim.SetBool(HuntingId, true);
                    _alerted = true;
                    break;
                case State.Chase:
                case State.Search:
                    _anim.SetBool(HuntingId, true);
                    _anim.SetBool(InvestigatingId, false);
                    break;
                case State.Attack:
                    Stop();
                    _landed = false;
                    _attack = UnityEngine.Random.Range(0, 3);
                    _anim.SetInteger(AttackIndexId, _attack);
                    _anim.SetTrigger(AttackId);
                    break;
                case State.Hit:
                    Stop();
                    break;
                case State.Dead:
                    Stop();
                    _anim.SetFloat(SpeedId, 0f);
                    break;
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || Current == State.Dead) return;
            _stateTime += dt;

            bool seen = CanSeePlayer();
            if (seen) { _lastKnown = _player.position; _lastSeen = Time.time; }
            ListenToPlayer(dt);
            float dist = _player ? Flat(_player.position - transform.position).magnitude : 999f;

            float speed = 0f;          // root speed asked of the animation (m/s)
            bool chasing = false;
            Vector3 face = Vector3.zero;

            switch (Current)
            {
                case State.Wander:
                    if (seen) { Enter(_alerted ? State.Chase : State.Alert); break; }
                    if (!_hasGoal || Arrived)
                    {
                        if (_hasGoal) { _hasGoal = false; _pause = UnityEngine.Random.Range(waypointPause.x, waypointPause.y); }
                        _pause -= dt;
                        if (_pause <= 0f) GoTo(NextWanderPoint());
                    }
                    else speed = Walk;
                    break;

                case State.Investigate:
                    if (seen) { Enter(_alerted ? State.Chase : State.Alert); break; }
                    if (!Arrived) speed = Walk;
                    else if ((_pause += dt) > investigateTime) Enter(State.Wander);
                    break;

                case State.Alert:
                    face = _lastKnown - transform.position;
                    // Rise and scream, then hunt (the Hunt state's tag says the clips are done).
                    if (_stateTime > 0.5f && _anim.GetCurrentAnimatorStateInfo(0).tagHash == HuntTag || _stateTime > 6f)
                        Enter(State.Chase);
                    break;

                case State.Chase:
                    chasing = true;
                    if (seen && dist <= attackRange && Time.time >= _nextAttack) { Enter(State.Attack); break; }
                    if (!seen && Time.time - _lastSeen > loseTargetTime) { Enter(State.Search); GoTo(_lastKnown); break; }
                    if (dist <= attackRange * 0.9f && seen) face = _player.position - transform.position; // in reach: stand and face
                    else
                    {
                        if (!_hasGoal || (_goal - _lastKnown).sqrMagnitude > 0.25f) GoTo(_lastKnown);
                        speed = runAnimSpeed * runRate;
                    }
                    break;

                case State.Search:
                    if (seen) { Enter(State.Chase); break; }
                    if (!Arrived) speed = Walk;
                    else if ((_pause += dt) > searchTime) { _alerted = false; Enter(State.Wander); }
                    break;

                case State.Attack:
                    if (_player) face = _player.position - transform.position;
                    float hitTime = attackHitTimes != null && _attack < attackHitTimes.Length ? attackHitTimes[_attack] : 1f;
                    if (_attack == 2 && headbuttGrabs && !_grabbing && !_landed && _stateTime >= grabStart && _stateTime < grabStart + 0.2f
                        && dist <= grabRange && _health && _health.BeginGrab(this, grabRelease - grabStart))
                        _grabbing = true;
                    if (!_landed && _stateTime >= hitTime)
                    {
                        _landed = true;
                        if (_grabbing || dist <= attackRange + 0.4f)
                        {
                            int dmg = attackDamage != null && _attack < attackDamage.Length ? attackDamage[_attack] : 15;
                            if (_health) _health.TakeDamage(dmg, transform.position);
                            if (_health && !_grabbing) _health.Shove(transform.position); // swipe / punch push the player back
                            AttackLanded?.Invoke(this);
                        }
                    }
                    if (_grabbing && _stateTime >= grabRelease) ReleaseGrab();
                    if (_stateTime > hitTime + 0.3f && !_grabbing && _anim.GetCurrentAnimatorStateInfo(0).tagHash == HuntTag)
                    {
                        _nextAttack = Time.time + attackCooldown;
                        Enter(State.Chase);
                    }
                    break;

                case State.Hit:
                    if (_stateTime > 0.4f && _anim.GetCurrentAnimatorStateInfo(0).tagHash == HuntTag)
                        Enter(State.Chase);
                    break;
            }
            if (Current == State.Investigate || Current == State.Search) { if (!Arrived) _pause = 0f; }

            Steer(speed, chasing, face, dt);
        }

        float Walk => walkAnimSpeed * walkRate;

        void Steer(float speed, bool chasing, Vector3 face, float dt)
        {
            float turn = chasing ? chaseTurnSpeed : turnSpeed;
            Vector3 dir = Vector3.zero;
            if (speed > 0f && _hasGoal && OnMesh)
            {
                _agent.speed = Mathf.Max(0.1f, speed);
                dir = Flat(_agent.desiredVelocity);
                if (dir.sqrMagnitude < 1e-4f) dir = Flat(_agent.steeringTarget - transform.position);
            }
            else if (face.sqrMagnitude > 0.01f) dir = Flat(face);

            float align = 1f;
            if (dir.sqrMagnitude > 1e-4f)
            {
                var target = Quaternion.LookRotation(dir.normalized, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turn * dt);
                // Turn first, then go: speed fades in as the body lines up with the path.
                align = Mathf.Clamp01(Vector3.Dot(transform.forward, dir.normalized));
                align *= align;
            }
            if (speed > 0f && OnMesh)
            {
                // Ease off on the last metre so root motion stops on the spot.
                float left = _agent.pathPending ? 9f : _agent.remainingDistance;
                speed *= Mathf.Clamp01(left / 1f) * 0.8f + 0.2f;
            }
            _speed = Mathf.MoveTowards(_speed, speed * align, 6f * dt);

            // Speed (m/s at playback 1) picks the blend; MoveRate is the playback rate that turns it into ground speed.
            float rate = _speed <= Walk ? walkRate : Mathf.Lerp(walkRate, runRate, Mathf.InverseLerp(Walk, runAnimSpeed * runRate, _speed));
            _anim.SetFloat(MoveRateId, rate);
            _anim.SetFloat(SpeedId, _speed / Mathf.Max(0.1f, rate), 0.1f, dt);

            _stepTimer -= dt;
            if (_speed > 0.15f && _stepTimer <= 0f)
            {
                _stepTimer = _speed > 1.5f ? stepInterval * 0.5f : stepInterval;
                Noise.Emit(transform.position, stepNoiseRadius, transform);
            }
        }

        /// <summary>Moves the root by an animation's horizontal root motion, kept on the NavMesh. From ZombieAnimator.</summary>
        public void ApplyRootMotion(Vector3 delta, float dt)
        {
            delta.y = 0f;
            Vector3 pos = transform.position + delta;
            if (OnMesh)
            {
                _agent.nextPosition = pos;          // the agent slides it along the NavMesh (walls, edges)
                pos = _agent.nextPosition;
                if (dt > 0f) _agent.velocity = delta / dt;
            }
            transform.position = pos;
        }

        Vector3 NextWanderPoint()
        {
            if (waypoints != null && waypoints.Length > 0)
            {
                if (waypoints.Length > 1)
                {
                    if (_wp + _wpDir >= waypoints.Length || _wp + _wpDir < 0) _wpDir = -_wpDir;
                    _wp += _wpDir;
                }
                return waypoints[_wp];
            }
            for (int i = 0; i < 8; i++)
            {
                var c = UnityEngine.Random.insideUnitCircle * wanderRadius;
                if (NavMesh.SamplePosition(_home + new Vector3(c.x, 0f, c.y), out var hit, 1f, NavMesh.AllAreas)) return hit.position;
            }
            return _home;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        void ReleaseGrab()
        {
            _grabbing = false;
            if (_health) _health.EndGrab(true);
        }

        /// <summary>Knocked off balance with no damage (the player broke free): stumbles back, then hunts again.</summary>
        public void Stagger()
        {
            if (Current == State.Dead) return;
            _grabbing = false; // the player already let go
            _anim.SetInteger(HitIndexId, 1);
            _anim.SetTrigger(HitId);
            _nextAttack = Time.time + attackCooldown + 1.5f;
            Enter(State.Hit);
        }

        bool PlayerDown => _health && _health.IsDead;

        bool CanSeePlayer()
        {
            if (!_player || PlayerDown) return false;
            Vector3 eye = transform.position + Vector3.up * eyeHeight;
            Vector3 target = _player.position + Vector3.up * (_pc ? _pc.EyeHeight * 0.75f : 1.2f);
            Vector3 to = target - eye;
            float d = to.magnitude;
            if (d > (Hunting ? huntSightRange : sightRange)) return false;
            if (d > closeSenseRadius)
            {
                float cone = Hunting ? Mathf.Min(360f, sightAngle * 2f) : sightAngle;
                if (Vector3.Angle(transform.forward, Flat(to)) > cone * 0.5f) return false;
            }
            if (Physics.Raycast(eye, to / d, out var hit, d, sightBlockers, QueryTriggerInteraction.Ignore)
                && hit.transform.root != _player.root) return false;
            return true;
        }

        void ListenToPlayer(float dt)
        {
            _hearTimer -= dt;
            if (_hearTimer > 0f || !_pc || PlayerDown) return;
            _hearTimer = 0.25f;
            float moving = _pc.Velocity.magnitude;
            float r = moving < 0.3f ? 0f : _pc.IsSprinting ? hearSprint : _pc.IsCrouching ? hearCrouch : hearWalk;
            if (r <= 0f || Flat(_player.position - transform.position).magnitude > r) return;
            Heard(_player.position);
        }

        void OnNoise(Vector3 pos, float radius, Transform source, Noise.Kind kind)
        {
            if (Current == State.Dead || PlayerDown || (source && source.GetComponentInParent<ZombieAI>())) return;
            if (Flat(pos - transform.position).magnitude > radius) return;
            Heard(pos);
        }

        void Heard(Vector3 pos)
        {
            switch (Current)
            {
                case State.Wander:
                case State.Investigate:
                    if (Current != State.Investigate) Enter(State.Investigate);
                    _pause = 0f;
                    GoTo(pos);
                    break;
                case State.Search:
                case State.Chase:
                    _lastKnown = pos;
                    if (Current == State.Search) { _pause = 0f; GoTo(pos); }
                    break;
            }
        }

        /// <summary>Takes damage from <paramref name="from"/> (a world position): flinch or stumble, or die.</summary>
        public void TakeHit(int damage = 1, Vector3? from = null)
        {
            if (Current == State.Dead) return;
            health -= damage;
            Vector3 src = from ?? (_player ? _player.position : transform.position - transform.forward);
            _lastKnown = src; _lastSeen = Time.time; _alerted = true;
            _anim.SetBool(HuntingId, true);
            if (health <= 0) { Kill(src); return; }
            _anim.SetInteger(HitIndexId, damage > 1 ? 1 : UnityEngine.Random.Range(0, 2));
            _anim.SetTrigger(HitId);
            Enter(State.Hit);
        }

        /// <summary>Dies: falls backwards when struck from the front, forwards when struck from behind.</summary>
        public void Kill(Vector3? from = null)
        {
            if (Current == State.Dead) return;
            Vector3 src = from ?? (_player ? _player.position : transform.position + transform.forward);
            bool front = Vector3.Dot(transform.forward, Flat(src - transform.position)) >= 0f;
            _anim.SetInteger(DeathIndexId, front ? 0 : 1);
            _anim.SetTrigger(DieId);
            Enter(State.Dead);
        }
    }
}

using System;
using Survival.CameraRig;
using Survival.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Survival.Player
{
    /// <summary>
    /// Player hit points, taking damage (camera shake, red flash through PlayerHealthHUD), being grabbed by a
    /// zombie (input locked, pulled in front of it, optional mash-to-break-free), and dying (death clip, then
    /// restart with R or automatically).
    /// </summary>
    public class PlayerHealth : MonoBehaviour
    {
        public int maxHealth = 100;

        [Header("Hit feedback")]
        [Tooltip("Camera shake strength per hit (degrees).")]
        public float shakeAngle = 0.8f;
        public float shakeTime = 0.25f;

        [Header("Grab")]
        [Tooltip("Distance from the zombie the player is held at.")]
        public float holdDistance = 0.75f;
        [Tooltip("Seconds to pull the player into place.")]
        public float snapTime = 0.15f;
        [Tooltip("Knockback distance when the zombie lets go or the player breaks free.")]
        public float releaseKnockback = 1f;
        [Tooltip("Mashing the break-free key escapes the grab early.")]
        public bool breakFreeEnabled = true;
        [Tooltip("Presses needed to break free.")]
        public int breakFreePresses = 7;

        [Header("Knockback")]
        [Tooltip("Seconds the knockback slide takes when there is no animator to drive it.")]
        public float knockbackTime = 0.8f;
        [Tooltip("Metres the stagger clip steps back before control returns (Stagger Lock Time); scaled to Release Knockback.")]
        public float staggerClipTravel = 0.7f;
        [Tooltip("Share of the wall-impact clip's forward stumble (off the wall) that moves the player. 1 = feet stay planted.")]
        [Range(0f, 1f)] public float wallImpactTravel = 1f;
        [Tooltip("Room kept beside the player when slammed into a wall (corners, furniture), so flung arms and legs don't sink into it.")]
        public float wallSideClearance = 0.5f;
        [Tooltip("The wall bounce stops this close to a zombie, instead of walking through it.")]
        public float zombieClearance = 0.7f;
        [Tooltip("Seconds input stays locked by a stagger in open space.")]
        public float staggerLockTime = 1.1f;
        [Tooltip("Seconds input stays locked after slamming into a wall.")]
        public float wallImpactLockTime = 0.9f;
        [Tooltip("Seconds slumped against the wall, dazed, after a hard hit.")]
        public float dazedTime = 1.5f;
        [Tooltip("Seconds to blend from the slump back up to standing.")]
        public float getUpTime = 0.5f;
        [Tooltip("At or below this health every knockback into a wall is a hard one (slump).")]
        public int hardHitHealth = 30;
        [Tooltip("Camera shake for hitting a wall (degrees).")]
        public float wallShake = 1.4f;
        [Tooltip("What the player can be knocked into (the player and zombies sit on Ignore Raycast).")]
        public LayerMask obstacleMask = ~(1 << 2);

        [Header("Death")]
        [Tooltip("Seconds after death before the scene restarts by itself (0 = only on R).")]
        public float autoRestartDelay = 8f;

        public int Current { get; private set; }
        public bool IsDead { get; private set; }
        public bool IsGrabbed => _grabber != null;
        /// <summary>0..1 progress of the break-free mash while grabbed.</summary>
        public float BreakFreeProgress => breakFreePresses > 0 ? Mathf.Clamp01((float)_presses / breakFreePresses) : 0f;

        /// <summary>Damage taken (amount, attacker position).</summary>
        public event Action<int, Vector3> Damaged;
        public event Action Died;
        /// <summary>The player was knocked into an obstacle (contact point). Hook a thud sound here.</summary>
        public event Action<Vector3> WallHit;

        enum Knock { None = 0, Stagger = 1, Impact = 2, Slump = 3 }
        Knock _kb;
        float _kbT, _kbDist, _kbDone;
        ZombieAI[] _zombies = Array.Empty<ZombieAI>();
        bool _kbHard, _grabHurt;
        /// <summary>Being knocked back, against a wall, or slumped (input locked).</summary>
        public bool IsKnockedBack => _kb != Knock.None;
        public bool IsSlumped => _kb == Knock.Slump;

        static readonly int GrabbedId = Animator.StringToHash("Grabbed");
        static readonly int HitId = Animator.StringToHash("Hit");
        static readonly int KnockId = Animator.StringToHash("Knock");
        static readonly int DieId = Animator.StringToHash("Die");
        static readonly int DeathIndexId = Animator.StringToHash("DeathIndex");

        IsoPlayerController _pc;
        Animator _anim;
        CameraShake _shake;
        ZombieAI _grabber;
        float _grabTime, _grabLength, _deadTime;
        Vector3 _knockDir;
        CharacterController _cc;
        static readonly RaycastHit[] Hits = new RaycastHit[12];
        int _presses;
        InputAction _struggle, _restart;

        void Awake()
        {
            Current = maxHealth;
            _pc = GetComponent<IsoPlayerController>();
            _cc = GetComponent<CharacterController>();
            _anim = GetComponentInChildren<Animator>();
            _struggle = new InputAction("BreakFree", InputActionType.Button);
            _struggle.AddBinding("<Keyboard>/space");
            _struggle.AddBinding("<Gamepad>/buttonSouth");
            _struggle.performed += _ => { if (IsGrabbed && breakFreeEnabled) _presses++; };
            _restart = new InputAction("Restart", InputActionType.Button);
            _restart.AddBinding("<Keyboard>/r");
            _restart.AddBinding("<Gamepad>/start");
            _restart.performed += _ => { if (IsDead) Restart(); };
        }

        void Start()
        {
            var cam = Camera.main;
            if (cam && !cam.TryGetComponent(out _shake)) _shake = cam.gameObject.AddComponent<CameraShake>();
        }

        void OnEnable() { _struggle.Enable(); _restart.Enable(); }
        void OnDisable() { _struggle.Disable(); _restart.Disable(); }
        void OnDestroy() { _struggle.Dispose(); _restart.Dispose(); }

        /// <summary>Takes damage from an attacker at <paramref name="from"/>.</summary>
        public void TakeDamage(int amount, Vector3 from)
        {
            if (IsDead || amount <= 0) return;
            Current = Mathf.Max(0, Current - amount);
            if (_shake) _shake.Shake(shakeAngle * Mathf.Clamp(amount / 15f, 0.6f, 2f), shakeTime);
            Damaged?.Invoke(amount, from);
            if (Current == 0) { Die(from); return; }
            if (IsGrabbed) _grabHurt = true;
            // Upper-body flinch (its own layer, so the legs keep walking); the grab has its own clip.
            if (_anim && !IsGrabbed) _anim.SetTrigger(HitId);
        }

        /// <summary>
        /// A zombie grabs the player for <paramref name="seconds"/>: input locked, pulled in front of it.
        /// Returns false when the player is dead or already held.
        /// </summary>
        public bool BeginGrab(ZombieAI zombie, float seconds)
        {
            if (IsDead || IsGrabbed || IsKnockedBack || !zombie) return false;
            _grabHurt = false;
            _grabber = zombie;
            _grabTime = 0f;
            _grabLength = seconds;
            _presses = 0;
            if (_pc) _pc.InputLocked = true;
            if (_anim) _anim.SetBool(GrabbedId, true);
            return true;
        }

        /// <summary>Ends the grab; <paramref name="knockback"/> pushes the player away from the zombie.</summary>
        public void EndGrab(bool knockback)
        {
            if (!IsGrabbed) return;
            var z = _grabber;
            _grabber = null;
            if (_anim) _anim.SetBool(GrabbedId, false);
            if (!IsDead && _pc) _pc.InputLocked = false;
            // A headbutt that landed (or low health) slams the player hard: a wall then means a dazed slump.
            if (knockback && z && !IsDead)
                Knockback(Flat(transform.position - z.transform.position), releaseKnockback, _grabHurt || Current <= hardHitHealth);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (IsGrabbed) UpdateGrab(dt);
            if (_kb != Knock.None) UpdateKnockback(dt);
            if (IsDead && autoRestartDelay > 0f && (_deadTime += dt) > autoRestartDelay) Restart();
        }

        void UpdateGrab(float dt)
        {
            _grabTime += dt;
            var z = _grabber;
            if (!z || z.Current == ZombieAI.State.Dead) { EndGrab(false); return; }

            // Pull into place in front of the zombie and face it.
            Vector3 hold = z.transform.position + z.transform.forward * holdDistance;
            Vector3 to = Flat(hold - transform.position);
            float k = snapTime > 0f ? Mathf.Clamp01(dt / snapTime * 3f) : 1f;
            if (_pc) _pc.Push(to * k);
            Vector3 face = Flat(z.transform.position - transform.position);
            if (face.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(face), 900f * dt);

            if (breakFreeEnabled && _presses >= breakFreePresses)
            {
                EndGrab(true);
                z.Stagger();
                return;
            }
            if (_grabTime >= _grabLength) EndGrab(true);
        }

        /// <summary>
        /// Knocks the player <paramref name="distance"/> metres along <paramref name="direction"/> with the stagger clip,
        /// input locked. Hitting an obstacle stops it flush against the surface with the wall-impact clip, or, when
        /// <paramref name="hard"/>, a dazed slump down the wall for <see cref="dazedTime"/>.
        /// </summary>
        public void Knockback(Vector3 direction, float distance, bool hard)
        {
            if (IsDead || IsGrabbed) return;
            direction = Flat(direction);
            if (direction.sqrMagnitude < 1e-4f) direction = -transform.forward;
            _knockDir = direction.normalized;
            _kbDist = Mathf.Max(0f, distance);
            _kbHard = hard || Current <= hardHitHealth;
            _kbT = _kbDone = 0f;
            _zombies = FindObjectsByType<ZombieAI>(FindObjectsSortMode.None);
            // The stagger clip reels backwards: face away from the push.
            transform.rotation = Quaternion.LookRotation(-_knockDir);
            if (_pc) _pc.InputLocked = true;
            SetKnock(Knock.Stagger);
        }

        void SetKnock(Knock k)
        {
            _kb = k;
            _kbT = 0f;
            if (_anim) _anim.SetInteger(KnockId, (int)k);
        }

        void UpdateKnockback(float dt)
        {
            _kbT += dt;
            switch (_kb)
            {
                case Knock.Stagger when _anim: // the clip's root motion drives it (KnockbackRootMotion)
                    if (_kbT >= staggerLockTime) EndKnockback(getUpTime * 0.5f);
                    break;
                case Knock.Stagger:
                {
                    float t = Mathf.Clamp01(_kbT / Mathf.Max(0.01f, knockbackTime));
                    float target = _kbDist * (1f - (1f - t) * (1f - t)); // eases out like the stagger steps
                    float step = target - _kbDone;
                    if (step > 0f)
                    {
                        if (SweepObstacle(step, out var hit))
                        {
                            float move = Mathf.Max(0f, hit.distance - 0.02f);
                            if (_pc) _pc.Push(_knockDir * move);
                            HitWall(hit);
                            return;
                        }
                        if (_pc) _pc.Push(_knockDir * step);
                        _kbDone = target;
                    }
                    if (_kbT >= staggerLockTime) EndKnockback(getUpTime * 0.5f);
                    break;
                }
                case Knock.Impact:
                    if (_kbT >= wallImpactLockTime) EndKnockback(0.25f);
                    break;
                case Knock.Slump:
                    if (_kbT >= dazedTime) EndKnockback(getUpTime);
                    break;
            }
        }

        /// <summary>Root motion of the knockback clips, from PlayerAnimator: stagger travel scaled to the knockback
        /// distance and stopped at obstacles; the wall-impact stumble off the wall, short of any zombie.</summary>
        public void KnockbackRootMotion(Vector3 delta)
        {
            if (!_pc) return;
            delta = Flat(delta);
            float len = delta.magnitude;
            if (len < 1e-5f) return;
            if (_kb == Knock.Stagger)
            {
                float step = len * _kbDist / Mathf.Max(0.05f, staggerClipTravel);
                // Never further than the knockback distance, and only ever away from the zombie.
                step = Mathf.Min(step, Mathf.Max(0f, _kbDist * 1.05f - _kbDone));
                if (step <= 0f) return;
                if (SweepObstacle(step, out var hit))
                {
                    _pc.Push(_knockDir * Mathf.Max(0f, hit.distance - 0.02f));
                    HitWall(hit);
                    return;
                }
                _pc.Push(_knockDir * step);
                _kbDone += step;
            }
            else if (_kb == Knock.Impact && wallImpactTravel > 0f)
            {
                Vector3 move = delta * wallImpactTravel;
                Vector3 next = transform.position + move;
                foreach (var z in _zombies)
                    if (z && z.Current != ZombieAI.State.Dead && Flat(next - z.transform.position).magnitude < zombieClearance
                        && Vector3.Dot(move, z.transform.position - transform.position) > 0f) return;
                _pc.Push(move);
            }
        }

        // Capsule sweep along the knockback, ignoring triggers, the player itself, zombies and open doors.
        bool SweepObstacle(float distance, out RaycastHit best)
        {
            best = default;
            if (!_cc) return false;
            float r = _cc.radius * 0.95f;
            Vector3 c = transform.TransformPoint(_cc.center);
            float half = Mathf.Max(0f, _cc.height * 0.5f - _cc.radius);
            Vector3 a = c + Vector3.up * (half + 0.05f), b = c - Vector3.up * Mathf.Max(0f, half - _cc.stepOffset);
            int n = Physics.CapsuleCastNonAlloc(a, b, r, _knockDir, Hits, distance + 0.05f, obstacleMask, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.distance <= 0f || h.collider.transform.root == transform.root) continue;
                if (h.collider.GetComponentInParent<ZombieAI>()) continue;
                var door = h.collider.GetComponentInParent<Door>();
                if (door && door.IsOpen) continue;
                if (Vector3.Dot(h.normal, _knockDir) > -0.2f) continue; // grazing, not facing the push
                if (h.distance < nearest) { nearest = h.distance; best = h; }
            }
            return nearest < float.MaxValue;
        }

        void HitWall(RaycastHit hit)
        {
            // Back flush to the surface: face straight out of it.
            Vector3 away = Flat(hit.normal);
            if (away.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(away.normalized);
            KeepClear(away.normalized);
            if (_shake) _shake.Shake(wallShake, 0.3f);
            WallHit?.Invoke(hit.point);
            SetKnock(_kbHard ? Knock.Slump : Knock.Impact);
        }

        // Slides the player off nearby surfaces: the wall behind stays at the capsule's radius, anything to the
        // sides (a corner, a cabinet) is kept wallSideClearance away, so the slump's spread arms and legs fit.
        void KeepClear(Vector3 outOfWall)
        {
            if (!_pc || !_cc) return;
            Vector3 push = Vector3.zero;
            Vector3 o = transform.position + Vector3.up * 0.35f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 d = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;
                float back = Mathf.Max(0f, Vector3.Dot(d, -outOfWall));
                float need = Mathf.Lerp(wallSideClearance, _cc.radius + 0.02f, back * back);
                if (!Physics.Raycast(o, d, out var h, need, obstacleMask, QueryTriggerInteraction.Ignore)) continue;
                if (h.collider.transform.root == transform.root || h.collider.GetComponentInParent<ZombieAI>()) continue;
                var door = h.collider.GetComponentInParent<Door>();
                if (door && door.IsOpen) continue;
                push -= d * (need - h.distance);
            }
            push = Vector3.ClampMagnitude(Flat(push), 0.35f);
            if (push.sqrMagnitude > 1e-6f) _pc.Push(push);
        }

        void EndKnockback(float blend)
        {
            SetKnock(Knock.None);
            if (!IsDead && !IsGrabbed && _pc) _pc.InputLocked = false;
        }

        void Die(Vector3 from)
        {
            IsDead = true;
            if (_kb != Knock.None) SetKnock(Knock.None);
            _deadTime = 0f;
            if (IsGrabbed) EndGrab(false);
            if (_pc) _pc.InputLocked = true;
            if (_anim)
            {
                // Struck from the front: fall backwards ("death from the front"); from behind: "death from the back".
                bool front = Vector3.Dot(transform.forward, Flat(from - transform.position)) >= 0f;
                _anim.SetInteger(DeathIndexId, front ? 0 : 1);
                _anim.SetTrigger(DieId);
            }
            Died?.Invoke();
        }

        /// <summary>Reloads the current scene.</summary>
        public void Restart()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.buildIndex >= 0) { SceneManager.LoadScene(scene.buildIndex); return; }
#if UNITY_EDITOR
            // Test scenes that are not in the build list still restart in the Editor.
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#endif
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}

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
        public float releaseKnockback = 1.2f;
        [Tooltip("Push from a swipe or punch. In the open it is a short slide (the player keeps control); an obstacle within reach behind means the wall hit.")]
        public float hitShove = 0.4f;
        [Tooltip("Seconds the swipe/punch slide takes.")]
        public float hitShoveTime = 0.15f;
        [Tooltip("Temporary: log each knockback (what was behind the player, which reaction played) to the Console.")]
        public bool logKnockback = true;
        [Tooltip("Mashing the break-free key escapes the grab early.")]
        public bool breakFreeEnabled = true;
        [Tooltip("Presses needed to break free.")]
        public int breakFreePresses = 7;

        [Header("Knockback")]
        [Tooltip("Seconds the knockback slide takes (it eases out, like the stagger clip's steps back).")]
        public float knockbackTime = 0.8f;
        [Tooltip("Seconds input stays locked by a stagger in open space.")]
        public float staggerLockTime = 1.1f;
        [Tooltip("Seconds resting with the shoulders against the wall after the wall hit, before standing up.")]
        public float wallLeanTime = 0.7f;
        [Tooltip("Seconds to slide the player's back flush against the obstacle it hit.")]
        public float wallSnapTime = 0.1f;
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

        // Recover: the animator is blending back to standing; input stays locked until it is there.
        enum Knock { None = 0, Stagger = 1, Impact = 2, Slump = 3, Recover = 4, Lean = 5 }
        Knock _kb;
        float _kbT, _kbDist, _kbDone;
        bool _kbHard, _grabHurt;
        float _shoveLeft, _shoveSpeed;
        Vector3 _shoveDir;
        Vector3 _snapFrom, _snapTo;
        Quaternion _snapRotFrom, _snapRot;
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
            else if (_shoveLeft > 0f) UpdateShove(dt);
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
        /// <summary>
        /// A swipe or punch pushes the player <see cref="hitShove"/> away from <paramref name="from"/>. In the open it is
        /// a short slide and the player keeps control; with an obstacle within reach behind, the player snaps against
        /// it and plays the wall hit (the dazed slump at low health).
        /// </summary>
        public void Shove(Vector3 from)
        {
            if (IsDead || IsGrabbed || IsKnockedBack || hitShove <= 0f) return;
            Vector3 dir = Flat(transform.position - from);
            if (dir.sqrMagnitude < 1e-4f) dir = -transform.forward;
            _knockDir = dir.normalized;
            _kbHard = Current <= hardHitHealth;
            if (SweepObstacle(hitShove, out var hit))
            {
                Log($"shove {hitShove:F2} m: {Describe(hit)} -> wall hit ({(_kbHard ? "slump" : "impact")})");
                if (_pc) { _pc.Push(_knockDir * Mathf.Max(0f, hit.distance - 0.02f)); _pc.InputLocked = true; }
                _shoveLeft = 0f;
                HitWall(hit);
                return;
            }
            Log($"shove {hitShove:F2} m: nothing behind within reach -> slide, keep control");
            _shoveDir = _knockDir;
            _shoveLeft = hitShove;
            _shoveSpeed = hitShove / Mathf.Max(0.01f, hitShoveTime);
        }

        void UpdateShove(float dt)
        {
            float step = Mathf.Min(_shoveLeft, _shoveSpeed * dt);
            _shoveLeft -= step;
            if (_pc) _pc.Push(_shoveDir * step);
        }

        string Describe(RaycastHit h) =>
            $"{h.collider.name} (layer {LayerMask.LayerToName(h.collider.gameObject.layer)}) at {h.distance:F2} m behind";

        void Log(string msg)
        {
            if (logKnockback) Debug.Log($"[Knockback] {msg}  (HP {Current}, pos {transform.position.x:F2},{transform.position.z:F2})", this);
        }

        public void Knockback(Vector3 direction, float distance, bool hard)
        {
            if (IsDead || IsGrabbed) return;
            _shoveLeft = 0f;
            direction = Flat(direction);
            if (direction.sqrMagnitude < 1e-4f) direction = -transform.forward;
            _knockDir = direction.normalized;
            _kbDist = Mathf.Max(0f, distance);
            _kbHard = hard || Current <= hardHitHealth;
            _kbT = _kbDone = 0f;
            // The stagger clip reels backwards: face away from the push.
            transform.rotation = Quaternion.LookRotation(-_knockDir);
            if (_pc) _pc.InputLocked = true;
            if (logKnockback)
            {
                bool near = SweepObstacle(_kbDist, out var h);
                Log($"headbutt release {_kbDist:F2} m ({(_kbHard ? "hard" : "soft")}): "
                    + (near ? Describe(h) + $" -> wall hit ({(_kbHard ? "slump" : "impact")})" : "nothing behind within reach -> stagger"));
            }
            SetKnock(Knock.Stagger);
        }

        void SetKnock(Knock k)
        {
            _kb = k;
            _kbT = 0f;
            if (_anim) _anim.SetInteger(KnockId, k == Knock.Recover ? 0 : (int)k); // Lean = 5
        }

        void UpdateKnockback(float dt)
        {
            _kbT += dt;
            switch (_kb)
            {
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
                    UpdateSnap();
                    // Control only comes back once the whole wall-hit clip has played.
                    if (!_anim) { if (_kbT >= 1.7f) SetKnock(Knock.Recover); break; }
                    // After the hit clip: rest against the wall (if the controller has that state), then stand up.
                    if (StateAt(ImpactState, 0.85f) || _kbT > 5f)
                        SetKnock(wallLeanTime > 0f && _anim.HasState(0, LeanState) ? Knock.Lean : Knock.Recover);
                    break;
                case Knock.Lean:
                    UpdateSnap();
                    if (_kbT >= wallLeanTime + 0.3f) SetKnock(Knock.Recover); // + the blend into the lean
                    break;
                case Knock.Slump:
                    UpdateSnap();
                    if (_kbT >= dazedTime) SetKnock(Knock.Recover);
                    break;
                case Knock.Recover:
                    // ...and the blend back to standing has finished.
                    if (!_anim || _kbT > 2f || (_kbT > 0.05f && !_anim.IsInTransition(0) && _anim.GetCurrentAnimatorStateInfo(0).tagHash != KnockbackTag))
                        EndKnockback(0f);
                    break;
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
                if (h.collider.transform.root == transform.root) continue;
                if (h.collider.GetComponentInParent<ZombieAI>()) continue;
                var door = h.collider.GetComponentInParent<Door>();
                if (door && door.IsOpen) continue;
                if (h.distance <= 0f)
                {
                    // Already touching it (the controller's skin stopped the slide): the cast reports no contact
                    // point, so take the obstacle's nearest point, or assume the player is flush with it.
                    Vector3 o = transform.position + Vector3.up * (_cc.center.y);
                    Vector3 p = o + _knockDir * (_cc.radius + _cc.skinWidth);
                    if (h.collider is BoxCollider || h.collider is SphereCollider || h.collider is CapsuleCollider
                        || (h.collider is MeshCollider mc && mc.convex))
                        p = h.collider.ClosestPoint(o);
                    Vector3 n2 = Flat(o - p);
                    h.point = p;
                    h.normal = n2.sqrMagnitude > 1e-4f ? n2.normalized : -_knockDir;
                    h.distance = 0f;
                }
                if (Vector3.Dot(h.normal, _knockDir) > -0.2f) continue; // grazing, not facing the push
                if (h.distance < nearest) { nearest = h.distance; best = h; }
            }
            return nearest < float.MaxValue;
        }

        static readonly int ImpactState = Animator.StringToHash("WallImpact");
        static readonly int LeanState = Animator.StringToHash("WallLean");
        static readonly int KnockbackTag = Animator.StringToHash("Knockback");

        bool StateAt(int state, float normalized)
        {
            var st = _anim.GetCurrentAnimatorStateInfo(0);
            return st.shortNameHash == state && !_anim.IsInTransition(0) && st.normalizedTime >= normalized;
        }

        bool StateDone(int state)
        {
            var st = _anim.GetCurrentAnimatorStateInfo(0);
            return st.shortNameHash == state && !_anim.IsInTransition(0) && st.normalizedTime >= 0.97f;
        }

        void UpdateSnap()
        {
            if (!_pc || _kbT > wallSnapTime + Time.deltaTime) return;
            float k = wallSnapTime > 0f ? Mathf.Clamp01(_kbT / wallSnapTime) : 1f;
            Vector3 want = Vector3.Lerp(_snapFrom, _snapTo, k);
            _pc.Push(Flat(want - transform.position));
            transform.rotation = Quaternion.Slerp(_snapRotFrom, _snapRot, k);
        }

        void HitWall(RaycastHit hit)
        {
            // Back flush to the surface: the capsule's edge on the obstacle's plane, facing straight out of it.
            Vector3 away = Flat(hit.normal);
            away = away.sqrMagnitude > 1e-4f ? away.normalized : -_knockDir;
            float gap = Vector3.Dot(Flat(transform.position - hit.point), away);
            float want = (_cc ? _cc.radius + _cc.skinWidth : 0.3f) + 0.01f;
            _snapFrom = transform.position;
            _snapTo = transform.position + away * (want - gap);
            _snapRotFrom = transform.rotation;
            _snapRot = Quaternion.LookRotation(away);
            if (_shake) _shake.Shake(wallShake, 0.3f);
            if (_anim) { _anim.ResetTrigger(HitId); _anim.Play("Empty", 1, 0f); } // no upper-body flinch over the wall hit
            WallHit?.Invoke(hit.point);
            SetKnock(_kbHard ? Knock.Slump : Knock.Impact);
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

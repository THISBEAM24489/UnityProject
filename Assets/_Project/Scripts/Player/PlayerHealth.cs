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
        [Tooltip("How far the player is pushed back when released.")]
        public float releaseKnockback = 0.7f;
        [Tooltip("Mashing the break-free key escapes the grab early.")]
        public bool breakFreeEnabled = true;
        [Tooltip("Presses needed to break free.")]
        public int breakFreePresses = 7;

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

        static readonly int GrabbedId = Animator.StringToHash("Grabbed");
        static readonly int HitId = Animator.StringToHash("Hit");
        static readonly int DieId = Animator.StringToHash("Die");
        static readonly int DeathIndexId = Animator.StringToHash("DeathIndex");

        IsoPlayerController _pc;
        Animator _anim;
        CameraShake _shake;
        ZombieAI _grabber;
        float _grabTime, _grabLength, _deadTime, _knock;
        Vector3 _knockDir;
        int _presses;
        InputAction _struggle, _restart;

        void Awake()
        {
            Current = maxHealth;
            _pc = GetComponent<IsoPlayerController>();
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
            // Upper-body flinch (its own layer, so the legs keep walking); the grab has its own clip.
            if (_anim && !IsGrabbed) _anim.SetTrigger(HitId);
        }

        /// <summary>
        /// A zombie grabs the player for <paramref name="seconds"/>: input locked, pulled in front of it.
        /// Returns false when the player is dead or already held.
        /// </summary>
        public bool BeginGrab(ZombieAI zombie, float seconds)
        {
            if (IsDead || IsGrabbed || !zombie) return false;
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
            if (knockback && z)
            {
                _knockDir = Flat(transform.position - z.transform.position).normalized;
                _knock = releaseKnockback;
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (IsGrabbed) UpdateGrab(dt);
            if (_knock > 0f && _pc)
            {
                float step = Mathf.Min(_knock, releaseKnockback * 4f * dt);
                _knock -= step;
                _pc.Push(_knockDir * step);
            }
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

        void Die(Vector3 from)
        {
            IsDead = true;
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

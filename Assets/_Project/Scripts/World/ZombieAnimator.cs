using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Sits on the zombie model next to its Animator. With a ZombieAI on the enemy root, the AI sets the
    /// parameters and this forwards the clips' root motion to it (OnAnimatorMove). Without one (a plain
    /// PatrolMover walker) it reads how fast the root moves and plays the walk in place to match.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class ZombieAnimator : MonoBehaviour
    {
        [Tooltip("The enemy root. Empty = the parent.")]
        public Transform mover;
        [Tooltip("Damping time for Speed (walker mode).")]
        public float speedDamping = 0.15f;
        [Tooltip("Ground speed (m/s) of the walk clip at playback 1 (walker mode). Set from the clip by the setup.")]
        public float clipWalkSpeed = 0.26f;
        [Tooltip("Playback rate range used for stride matching (walker mode).")]
        public Vector2 walkRateRange = new Vector2(0.5f, 4f);

        static readonly int Speed = Animator.StringToHash("Speed");
        static readonly int MoveRate = Animator.StringToHash("MoveRate");

        Animator _anim;
        ZombieAI _ai;
        Vector3 _last;
        float _speed;

        bool AIDriven => _ai && _ai.isActiveAndEnabled;

        void Awake()
        {
            _anim = GetComponent<Animator>();
            _anim.applyRootMotion = false;
            if (!mover) mover = transform.parent ? transform.parent : transform;
            _ai = mover.GetComponent<ZombieAI>();
            _last = mover.position;
        }

        void Update()
        {
            if (AIDriven) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Vector3 d = mover.position - _last; d.y = 0f;
            _last = mover.position;
            _speed = Mathf.Lerp(_speed, d.magnitude / dt, 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, speedDamping)));
            float rate = Mathf.Clamp(_speed / Mathf.Max(0.05f, clipWalkSpeed), walkRateRange.x, walkRateRange.y);
            _anim.SetFloat(MoveRate, _speed > 0.05f ? rate : 1f);
            _anim.SetFloat(Speed, _speed > 0.05f ? clipWalkSpeed : 0f);
        }

        void OnAnimatorMove()
        {
            // Walker mode keeps the clips in place: the mover owns the position.
            if (AIDriven) _ai.ApplyRootMotion(_anim.deltaPosition, Time.deltaTime);
        }

        /// <summary>Hit reaction (ZombieAI), or nothing on a plain walker.</summary>
        public void PlayHit() { if (_ai) _ai.TakeHit(); }

        /// <summary>Death (ZombieAI), or the Die trigger on a plain walker.</summary>
        public void PlayDeath() { if (_ai) _ai.Kill(); else _anim.SetTrigger("Die"); }
    }
}

using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Drives the ZombieLocomotion Animator Controller from how fast the enemy root actually moves
    /// (PatrolMover, later the AI). Sits on the character model next to its Animator; root motion is off,
    /// the mover owns the position. The walk plays faster or slower so the stride covers the ground moved.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class ZombieAnimator : MonoBehaviour
    {
        [Tooltip("The object that moves (the enemy root). Empty = the parent.")]
        public Transform mover;
        [Tooltip("Damping time for Speed.")]
        public float speedDamping = 0.15f;
        [Tooltip("Ground speed (m/s) at which the walk clip plays at normal rate. Set from the clip by the setup.")]
        public float clipWalkSpeed = 1f;
        [Tooltip("Playback rate range used for stride matching.")]
        public Vector2 walkRateRange = new Vector2(0.5f, 1.6f);

        static readonly int Speed = Animator.StringToHash("Speed");
        static readonly int WalkRate = Animator.StringToHash("WalkRate");
        static readonly int Attack = Animator.StringToHash("Attack");
        static readonly int Die = Animator.StringToHash("Die");

        Animator _anim;
        Vector3 _last;
        float _speed;

        void Awake()
        {
            _anim = GetComponent<Animator>();
            _anim.applyRootMotion = false;
            if (!mover) mover = transform.parent ? transform.parent : transform;
            _last = mover.position;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Vector3 d = mover.position - _last; d.y = 0f;
            _last = mover.position;
            _speed = Mathf.Lerp(_speed, d.magnitude / dt, 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, speedDamping)));
            _anim.SetFloat(Speed, _speed);
            _anim.SetFloat(WalkRate, Mathf.Clamp(_speed / Mathf.Max(0.05f, clipWalkSpeed), walkRateRange.x, walkRateRange.y));
        }

        /// <summary>Plays the attack clip (when the controller has one).</summary>
        public void PlayAttack() => _anim.SetTrigger(Attack);

        /// <summary>Plays the death clip (when the controller has one).</summary>
        public void PlayDeath() => _anim.SetTrigger(Die);
    }
}

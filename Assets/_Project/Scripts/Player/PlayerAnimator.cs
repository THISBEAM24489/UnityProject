using UnityEngine;

namespace Survival.Player
{
    /// <summary>
    /// Drives the PlayerLocomotion Animator Controller from IsoPlayerController. Sits on the character model
    /// (a child of the player) next to its Animator.
    /// MoveX / MoveY are the model-local velocity in m/s: the blend trees place each clip at its own root speed,
    /// so the stride matches the ground speed. The player root still turns to the aim at once (flashlight, aim
    /// line and fog cone follow it); standing still, only the model lags behind with its feet planted: the spine
    /// twists toward the aim, and past <see cref="turnThreshold"/> a turn-in-place clip turns the model.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    [DefaultExecutionOrder(50)]
    public class PlayerAnimator : MonoBehaviour
    {
        public IsoPlayerController controller;

        [Tooltip("Damping time for MoveX / MoveY / Speed.")]
        public float moveDamping = 0.1f;
        [Tooltip("Multiplies the controller's velocity before it is fed to the blend trees (stride length vs speed).")]
        public float strideScale = 1f;

        [Tooltip("Adjust the Animator's playback speed so the blended stride covers exactly the ground the controller moves (no foot sliding).")]
        public bool matchStrideSpeed = true;
        [Tooltip("Playback speed range used for stride matching.")]
        public Vector2 strideSpeedRange = new Vector2(0.75f, 1.35f);

        [Header("Turn in place")]
        [Tooltip("Aim angle off the body (degrees) that starts a turn-in-place while standing still.")]
        public float turnThreshold = 70f;
        [Tooltip("Speed (m/s) below which the player counts as standing still.")]
        public float stillSpeed = 0.15f;
        [Tooltip("Share of the turn clip (normalized time) over which the body swings round to the aim.")]
        public Vector2 turnWindow = new Vector2(0.05f, 0.75f);
        [Tooltip("How fast the body catches up with the aim while moving (degrees per second).")]
        public float moveTurnSpeed = 720f;
        [Tooltip("Largest angle the body may lag behind the aim; past it the body is pulled along.")]
        public float maxLag = 150f;

        [Header("Upper body aim")]
        [Tooltip("Largest yaw (degrees) the spine, chest and neck take up together.")]
        public float maxTwist = 75f;

        [Header("Falling")]
        [Tooltip("Seconds off the ground before the fall animation plays (stairs and steps stay grounded).")]
        public float airTimeBeforeFall = 0.35f;

        static readonly int MoveX = Animator.StringToHash("MoveX");
        static readonly int MoveY = Animator.StringToHash("MoveY");
        static readonly int Speed = Animator.StringToHash("Speed");
        static readonly int Crouch = Animator.StringToHash("Crouch");
        static readonly int Aiming = Animator.StringToHash("Aiming");
        static readonly int TurnLeft = Animator.StringToHash("TurnLeft");
        static readonly int TurnRight = Animator.StringToHash("TurnRight");
        static readonly int Grounded = Animator.StringToHash("Grounded");
        static readonly int TurnTag = Animator.StringToHash("Turn");
        static readonly int LocomotionTag = Animator.StringToHash("Locomotion");
        PlayerHealth _health;
        static readonly int GrabbedTag = Animator.StringToHash("Grabbed");
        static readonly int KnockbackTag = Animator.StringToHash("Knockback");

        Animator _anim;
        CharacterController _cc;
        Transform _root;
        Transform[] _twistBones;
        float[] _twistShare;
        float _modelYaw;
        bool _turning;
        float _turnStartYaw;
        float _airTime;
        float _turnCooldown;
        float _speed;
        float _playback = 1f;

        /// <summary>Degrees the aim (player root) is ahead of the body (model), positive to the right.</summary>
        public float AimOffset => Mathf.DeltaAngle(_modelYaw, _root ? _root.eulerAngles.y : 0f);

        void Awake()
        {
            _anim = GetComponent<Animator>();
            _health = GetComponentInParent<PlayerHealth>();
            if (!controller) controller = GetComponentInParent<IsoPlayerController>();
            if (!controller) { enabled = false; return; }
            _root = controller.transform;
            _cc = controller.GetComponent<CharacterController>();
            _anim.applyRootMotion = false;
            _modelYaw = _root.eulerAngles.y;

            var ids = new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck };
            var shares = new[] { 0.3f, 0.3f, 0.25f, 0.15f };
            var bones = new System.Collections.Generic.List<Transform>();
            var sh = new System.Collections.Generic.List<float>();
            float total = 0f;
            for (int i = 0; i < ids.Length; i++)
            {
                var b = _anim.isHuman ? _anim.GetBoneTransform(ids[i]) : null;
                if (!b) continue;
                bones.Add(b); sh.Add(shares[i]); total += shares[i];
            }
            _twistBones = bones.ToArray();
            _twistShare = new float[sh.Count];
            for (int i = 0; i < sh.Count; i++) _twistShare[i] = sh[i] / Mathf.Max(0.01f, total);
        }

        void OnEnable() { if (controller) controller.RootMotionReceiver = true; }

        void OnDisable()
        {
            if (controller) controller.RootMotionReceiver = false;
            if (_root) transform.rotation = _root.rotation;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            Vector3 v = Quaternion.Euler(0f, -_modelYaw, 0f) * controller.DesiredVelocity;
            v.y = 0f;
            v *= strideScale;
            _speed = v.magnitude;
            _anim.SetFloat(MoveX, v.x, moveDamping, dt);
            _anim.SetFloat(MoveY, v.z, moveDamping, dt);
            _anim.SetFloat(Speed, _speed, moveDamping, dt);
            _anim.SetBool(Crouch, controller.IsCrouching);
            _anim.SetBool(Aiming, controller.IsAiming);

            _airTime = _cc && !_cc.isGrounded ? _airTime + dt : 0f;
            _anim.SetBool(Grounded, _airTime < airTimeBeforeFall);

            var st = _anim.GetCurrentAnimatorStateInfo(0);
            UpdatePlaybackSpeed(st, dt);

            _turnCooldown -= dt;
            if (_speed < stillSpeed && st.tagHash == LocomotionTag && !_anim.IsInTransition(0) && _turnCooldown <= 0f)
            {
                float a = AimOffset;
                if (Mathf.Abs(a) >= turnThreshold)
                {
                    _anim.SetTrigger(a > 0f ? TurnRight : TurnLeft);
                    _turnCooldown = 0.3f;
                }
            }
        }

        void UpdatePlaybackSpeed(AnimatorStateInfo st, float dt)
        {
            // The blend's own root speed (at playback 1) against the speed the controller really moves.
            float target = 1f;
            float ground = controller.DesiredVelocity.magnitude;
            float clip = _anim.velocity.magnitude / Mathf.Max(0.01f, _anim.speed);
            // With root motion the clips set the speed, so they always play at their own rate.
            if (matchStrideSpeed && !controller.useRootMotion && st.tagHash == LocomotionTag && ground > 0.5f && clip > 0.3f)
                target = Mathf.Clamp(ground / clip, strideSpeedRange.x, strideSpeedRange.y);
            _playback = Mathf.MoveTowards(_playback, target, 2f * dt);
            _anim.speed = _playback;
        }

        void OnAnimatorMove()
        {
            if (controller.RootMotionActive)
            {
                // Grab and knockback clips: PlayerHealth places the player itself, so only gravity applies.
                int tag = _anim.GetCurrentAnimatorStateInfo(0).tagHash;
                bool held = tag == GrabbedTag || tag == KnockbackTag
                    || (_anim.IsInTransition(0) && _anim.GetNextAnimatorStateInfo(0).tagHash is var n && (n == GrabbedTag || n == KnockbackTag));
                controller.ApplyRootMotion(held ? Vector3.zero : _anim.deltaPosition, Time.deltaTime);
            }
            // Knockback clips step the player themselves; PlayerHealth moves the controller along that travel and
            // stops it at walls, so the feet stay planted.
            if (_health && _health.IsKnockedBack)
            {
                int kt = _anim.GetCurrentAnimatorStateInfo(0).tagHash;
                bool knock = kt == KnockbackTag || (_anim.IsInTransition(0) && _anim.GetNextAnimatorStateInfo(0).tagHash == KnockbackTag);
                if (knock) _health.KnockbackRootMotion(_anim.deltaPosition);
            }

            // Horizontal root motion is discarded: the controller moves the player. A turn clip's own yaw varies
            // with the retarget, so the body is turned by the clip's progress instead and always lands on the aim.
            var st = _anim.GetCurrentAnimatorStateInfo(0);
            bool into = _anim.IsInTransition(0) && _anim.GetNextAnimatorStateInfo(0).tagHash == TurnTag;
            if (st.tagHash != TurnTag && !into) { _turning = false; return; }
            float nt = into ? _anim.GetNextAnimatorStateInfo(0).normalizedTime : st.normalizedTime;
            if (!_turning) { _turning = true; _turnStartYaw = _modelYaw; }
            float p = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(turnWindow.x, turnWindow.y, nt));
            float rootYaw = _root.eulerAngles.y;
            _modelYaw = _turnStartYaw + p * Mathf.DeltaAngle(_turnStartYaw, rootYaw);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            float rootYaw = _root.eulerAngles.y;
            var st = _anim.GetCurrentAnimatorStateInfo(0);
            bool planted = _speed < stillSpeed && (st.tagHash == LocomotionTag || st.tagHash == TurnTag);
            if (!planted)
                _modelYaw = Mathf.MoveTowardsAngle(_modelYaw, rootYaw, moveTurnSpeed * dt);
            float lag = Mathf.DeltaAngle(_modelYaw, rootYaw);
            if (Mathf.Abs(lag) > maxLag) _modelYaw = rootYaw - Mathf.Sign(lag) * maxLag;
            _modelYaw = Mathf.Repeat(_modelYaw, 360f);
            transform.rotation = Quaternion.Euler(0f, _modelYaw, 0f);

            // The upper body takes up the aim that the feet have not caught up with yet.
            float twist = Mathf.Clamp(AimOffset, -maxTwist, maxTwist);
            if (st.tagHash != LocomotionTag && st.tagHash != TurnTag) twist = 0f;
            if (Mathf.Abs(twist) < 0.01f) return;
            Vector3 up = Vector3.up;
            for (int i = 0; i < _twistBones.Length; i++)
                _twistBones[i].rotation = Quaternion.AngleAxis(twist * _twistShare[i], up) * _twistBones[i].rotation;
        }
    }
}

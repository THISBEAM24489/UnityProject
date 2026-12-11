using UnityEngine;
using UnityEngine.InputSystem;

namespace Survival.Player
{
    /// <summary>
    /// Camera-relative isometric movement for PC (WASD + mouse look) and mobile/gamepad (left stick).
    /// The on-screen joystick and buttons drive the virtual Gamepad, so all inputs share one binding.
    /// Also owns stance (standing / crouching) and the eye height that the fog of war sees from.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class IsoPlayerController : MonoBehaviour
    {
        [Header("Movement")]
        public float walkSpeed = 3.5f;
        public float sprintSpeed = 6f;
        public float aimSpeed = 2f;
        public float crouchSpeed = 1.8f;
        public float acceleration = 20f;
        public float turnSpeed = 900f;
        public float gravity = -20f;
        [Tooltip("Let the animation clips move the player (Animator root motion via PlayerAnimator). Input still picks the direction and gait; the clips set the speed. Off = the speeds above move the player and the clips play in place.")]
        public bool useRootMotion = true;

        [Header("Stance")]
        public float standHeight = 1.8f;
        [Tooltip("Low enough that the eyes (height x eyeRatio) drop below a 0.9 m counter.")]
        public float crouchHeight = 0.95f;
        [Tooltip("Eye height as a share of body height.")]
        public float eyeRatio = 0.92f;
        public float stanceChangeSpeed = 6f;
        [Tooltip("Visual root scaled with the body height (capsule + facing marker).")]
        public Transform visual;

        [Header("Aim")]
        [Tooltip("Seconds the player keeps facing the mouse after the mouse last moved.")]
        public float mouseAimHold = 2.5f;

        public Transform cameraTransform;

        InputAction _move;
        InputAction _sprint;
        InputAction _aim;
        InputAction _crouch;
        CharacterController _cc;
        Vector3 _velocity;
        Vector3 _rootVelocity;
        float _verticalSpeed;
        float _mouseAimTimer;
        float _height;
        Camera _cam;

        /// <summary>Horizontal velocity the player really moves at (from root motion when that drives it).</summary>
        public Vector3 Velocity => RootMotionActive ? _rootVelocity : _velocity;
        /// <summary>Horizontal velocity asked for by the input, with acceleration (what the animation blends from).</summary>
        public Vector3 DesiredVelocity => _velocity;
        /// <summary>Set by PlayerAnimator while it is ready to move the player with root motion.</summary>
        public bool RootMotionReceiver { get; set; }
        public bool RootMotionActive => useRootMotion && RootMotionReceiver && isActiveAndEnabled;
        /// <summary>While true the player ignores move, sprint, aim and crouch input and keeps its facing (grabbed, dead).</summary>
        public bool InputLocked { get; set; }

        /// <summary>Moves the player by a world-space offset through the CharacterController (grab pull, knockback).</summary>
        public void Push(Vector3 delta)
        {
            if (_cc && _cc.enabled) _cc.Move(delta);
        }
        /// <summary>Sprint held while actually moving (and not aiming or crouching).</summary>
        public bool IsSprinting { get; private set; }
        /// <summary>Aim down sights held: right mouse, gamepad left trigger, or the mobile AIM button.</summary>
        public bool IsAiming { get; private set; }
        /// <summary>Crouch toggled: C / left Ctrl, gamepad north button, or the mobile CROUCH button.</summary>
        public bool IsCrouching { get; private set; }
        /// <summary>Current eye height above the feet; follows the body height smoothly.</summary>
        public float EyeHeight => _height * eyeRatio;

        void Awake()
        {
            _cc = GetComponent<CharacterController>();
            _height = standHeight;

            _move = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            _move.AddBinding("<Gamepad>/leftStick");

            _sprint = new InputAction("Sprint", InputActionType.Button);
            _sprint.AddBinding("<Keyboard>/leftShift");
            _sprint.AddBinding("<Gamepad>/leftStickPress");
            _sprint.AddBinding("<Gamepad>/buttonEast");

            _aim = new InputAction("Aim", InputActionType.Button);
            _aim.AddBinding("<Mouse>/rightButton");
            _aim.AddBinding("<Gamepad>/leftTrigger");

            _crouch = new InputAction("Crouch", InputActionType.Button);
            _crouch.AddBinding("<Keyboard>/c");
            _crouch.AddBinding("<Keyboard>/leftCtrl");
            _crouch.AddBinding("<Gamepad>/buttonNorth");
            _crouch.performed += _ => { if (!InputLocked) IsCrouching = !IsCrouching; };
        }

        void OnEnable() { _move.Enable(); _sprint.Enable(); _aim.Enable(); _crouch.Enable(); }
        void OnDisable() { _move.Disable(); _sprint.Disable(); _aim.Disable(); _crouch.Disable(); }
        void OnDestroy() { _move.Dispose(); _sprint.Dispose(); _aim.Dispose(); _crouch.Dispose(); }

        void Start()
        {
            if (!cameraTransform && Camera.main) cameraTransform = Camera.main.transform;
            if (cameraTransform) _cam = cameraTransform.GetComponent<Camera>();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            Vector2 input = InputLocked ? Vector2.zero : Vector2.ClampMagnitude(_move.ReadValue<Vector2>(), 1f);

            // Camera-relative axes flattened onto the ground.
            Vector3 fwd = Vector3.forward;
            if (cameraTransform)
            {
                fwd = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up);
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(cameraTransform.up, Vector3.up);
                fwd.Normalize();
            }
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 moveDir = fwd * input.y + right * input.x;

            IsAiming = !InputLocked && _aim.IsPressed();
            bool wantSprint = !InputLocked && !IsAiming && _sprint.IsPressed() && input.sqrMagnitude > 0.04f;
            if (wantSprint && IsCrouching) IsCrouching = false; // sprinting stands you up
            IsSprinting = wantSprint;

            float speed = IsAiming ? aimSpeed : IsSprinting ? sprintSpeed : IsCrouching ? crouchSpeed : walkSpeed;
            _velocity = Vector3.MoveTowards(_velocity, moveDir * speed, acceleration * dt);

            if (_cc.isGrounded && _verticalSpeed < 0f) _verticalSpeed = -2f;
            _verticalSpeed += gravity * dt;

            // With root motion the single Move happens in ApplyRootMotion (Animator update), so isGrounded stays valid.
            if (!RootMotionActive) _cc.Move((_velocity + Vector3.up * _verticalSpeed) * dt);

            UpdateStance(dt);
            if (!InputLocked) UpdateFacing(moveDir, dt);
        }

        /// <summary>Moves the player by an animation's horizontal root motion plus gravity. Called from OnAnimatorMove.</summary>
        public void ApplyRootMotion(Vector3 delta, float dt)
        {
            if (!RootMotionActive || dt <= 0f) return;
            delta.y = 0f;
            _cc.Move(delta + Vector3.up * _verticalSpeed * dt);
            _rootVelocity = delta / dt;
        }

        void UpdateStance(float dt)
        {
            float target = IsCrouching ? crouchHeight : standHeight;
            _height = Mathf.MoveTowards(_height, target, stanceChangeSpeed * dt);
            _cc.height = _height;
            _cc.center = new Vector3(0f, _height * 0.5f, 0f);
            if (visual) visual.localScale = new Vector3(1f, _height / standHeight, 1f);
        }

        void UpdateFacing(Vector3 moveDir, float dt)
        {
            bool usingStick = _move.activeControl != null && _move.activeControl.device is Gamepad;
            var mouse = Mouse.current;
            bool mouseAiming = IsAiming && mouse != null && mouse.rightButton.isPressed;
            if (mouse != null && !usingStick && (mouseAiming || mouse.delta.ReadValue().sqrMagnitude > 0.01f))
                _mouseAimTimer = mouseAimHold;
            else if (usingStick)
                _mouseAimTimer = 0f;
            _mouseAimTimer -= dt;

            Vector3 lookDir = Vector3.zero;
            if (_mouseAimTimer > 0f && mouse != null && _cam)
            {
                Ray ray = _cam.ScreenPointToRay(mouse.position.ReadValue());
                var plane = new Plane(Vector3.up, transform.position);
                if (plane.Raycast(ray, out float enter))
                    lookDir = Vector3.ProjectOnPlane(ray.GetPoint(enter) - transform.position, Vector3.up);
            }
            else if (moveDir.sqrMagnitude > 0.01f && !IsAiming)
            {
                lookDir = moveDir;
            }

            if (lookDir.sqrMagnitude > 0.01f)
            {
                Quaternion target = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * dt);
            }
        }
    }
}

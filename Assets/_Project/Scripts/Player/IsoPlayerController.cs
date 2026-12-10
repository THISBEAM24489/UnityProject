using UnityEngine;
using UnityEngine.InputSystem;

namespace Survival.Player
{
    /// <summary>
    /// Camera-relative isometric movement for PC (WASD + mouse aim) and mobile/gamepad (left stick).
    /// The on-screen joystick drives the virtual Gamepad left stick, so both share one binding.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class IsoPlayerController : MonoBehaviour
    {
        [Header("Movement")]
        public float walkSpeed = 3.5f;
        public float sprintSpeed = 6f;
        public float aimSpeed = 2f;
        public float acceleration = 20f;
        public float turnSpeed = 900f;
        public float gravity = -20f;

        [Header("Aim")]
        [Tooltip("Seconds the player keeps facing the mouse after the mouse last moved.")]
        public float mouseAimHold = 2.5f;

        public Transform cameraTransform;

        InputAction _move;
        InputAction _sprint;
        InputAction _aim;
        CharacterController _cc;
        Vector3 _velocity;
        float _verticalSpeed;
        float _mouseAimTimer;
        Camera _cam;

        public Vector3 Velocity => _velocity;
        /// <summary>Sprint held while actually moving (and not aiming).</summary>
        public bool IsSprinting { get; private set; }
        /// <summary>Aim down sights held: right mouse, gamepad left trigger, or the mobile AIM button.</summary>
        public bool IsAiming { get; private set; }

        void Awake()
        {
            _cc = GetComponent<CharacterController>();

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
        }

        void OnEnable() { _move.Enable(); _sprint.Enable(); _aim.Enable(); }
        void OnDisable() { _move.Disable(); _sprint.Disable(); _aim.Disable(); }
        void OnDestroy() { _move.Dispose(); _sprint.Dispose(); _aim.Dispose(); }

        void Start()
        {
            if (!cameraTransform && Camera.main) cameraTransform = Camera.main.transform;
            if (cameraTransform) _cam = cameraTransform.GetComponent<Camera>();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            Vector2 input = Vector2.ClampMagnitude(_move.ReadValue<Vector2>(), 1f);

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

            IsAiming = _aim.IsPressed();
            IsSprinting = !IsAiming && _sprint.IsPressed() && input.sqrMagnitude > 0.04f;
            float speed = IsAiming ? aimSpeed : IsSprinting ? sprintSpeed : walkSpeed;
            _velocity = Vector3.MoveTowards(_velocity, moveDir * speed, acceleration * dt);

            if (_cc.isGrounded && _verticalSpeed < 0f) _verticalSpeed = -2f;
            _verticalSpeed += gravity * dt;

            _cc.Move((_velocity + Vector3.up * _verticalSpeed) * dt);

            UpdateFacing(moveDir, dt);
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

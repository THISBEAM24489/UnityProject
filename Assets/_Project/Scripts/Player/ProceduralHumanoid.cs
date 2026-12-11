using UnityEngine;

namespace Survival.Player
{
    /// <summary>
    /// Poses a humanoid character model from the player controller with no animation clips:
    /// arms down from the T-pose, a walk / sprint cycle driven by speed, a crouch that bends the
    /// knees and lowers the hips, and the flashlight arm raised while aiming.
    /// Stand-in until real locomotion clips are imported; then swap in an Animator Controller.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class ProceduralHumanoid : MonoBehaviour
    {
        public IsoPlayerController controller;
        public Animator animator;

        [Header("Walk")]
        [Tooltip("Metres covered by one full stride cycle (two steps) at walking speed.")]
        public float strideLength = 1.7f;
        public float thighSwing = 28f;
        public float sprintThighSwing = 42f;
        public float kneeSwing = 45f;
        public float armSwing = 22f;
        public float bob = 0.035f;
        public float sprintLean = 12f;

        [Header("Pose")]
        [Tooltip("Degrees the arms hang out from the body.")]
        public float armSpread = 9f;
        public float elbowBend = 12f;
        [Tooltip("Share of the body-height drop that goes into lowering the hips; the rest is the spine leaning in.")]
        public float crouchHipShare = 0.55f;
        public float crouchSpineLean = 22f;
        [Tooltip("Raise the right arm forward while aiming (the flashlight hand).")]
        public bool raiseArmWhenAiming = true;

        class Bone
        {
            public Transform t;
            public Quaternion rest;
        }

        Bone _hips, _spine, _chest;
        Bone _thighL, _thighR, _shinL, _shinR, _footL, _footR;
        Bone _armL, _armR, _foreL, _foreR;
        Vector3 _hipsRestPos;
        Quaternion _armCorrL, _armCorrR;   // root-space rotation that takes each arm from the T-pose down to the side
        Quaternion _aimCorrR;              // root-space rotation that takes the right arm forward
        Vector3 _foreAxisL, _foreAxisR;    // elbow hinge axes in the rest (T-pose) root space
        float _legLength;
        float _phase, _swing, _aim;
        CharacterController _cc;

        void Awake()
        {
            if (!controller) controller = GetComponentInParent<IsoPlayerController>();
            if (!animator) animator = GetComponentInChildren<Animator>();
            if (controller) _cc = controller.GetComponent<CharacterController>();
            if (!animator || !animator.isHuman) { enabled = false; return; }

            _hips = B(HumanBodyBones.Hips);
            _spine = B(HumanBodyBones.Spine);
            _chest = B(HumanBodyBones.Chest);
            _thighL = B(HumanBodyBones.LeftUpperLeg); _thighR = B(HumanBodyBones.RightUpperLeg);
            _shinL = B(HumanBodyBones.LeftLowerLeg); _shinR = B(HumanBodyBones.RightLowerLeg);
            _footL = B(HumanBodyBones.LeftFoot); _footR = B(HumanBodyBones.RightFoot);
            _armL = B(HumanBodyBones.LeftUpperArm); _armR = B(HumanBodyBones.RightUpperArm);
            _foreL = B(HumanBodyBones.LeftLowerArm); _foreR = B(HumanBodyBones.RightLowerArm);
            // No controller is assigned, so the Animator would only hold the rest pose; this script owns the bones.
            animator.enabled = false;
            if (_hips == null || _thighL == null || _shinL == null || _footL == null || _armL == null || _foreL == null
                || _thighR == null || _shinR == null || _footR == null || _armR == null || _foreR == null)
            { enabled = false; return; }

            _hipsRestPos = _hips.t.localPosition;
            _legLength = Vector3.Distance(_thighL.t.position, _shinL.t.position) + Vector3.Distance(_shinL.t.position, _footL.t.position);

            Vector3 downOutL = Quaternion.AngleAxis(-armSpread, Vector3.forward) * Vector3.down;
            Vector3 downOutR = Quaternion.AngleAxis(armSpread, Vector3.forward) * Vector3.down;
            Vector3 dirL = Local(_foreL.t.position - _armL.t.position);
            Vector3 dirR = Local(_foreR.t.position - _armR.t.position);
            _armCorrL = Quaternion.FromToRotation(dirL, downOutL);
            _armCorrR = Quaternion.FromToRotation(dirR, downOutR);
            _aimCorrR = Quaternion.FromToRotation(dirR, (Vector3.forward + Vector3.down * 0.15f).normalized);
            _foreAxisL = Quaternion.Inverse(_armCorrL) * Vector3.right;
            _foreAxisR = Quaternion.Inverse(_armCorrR) * Vector3.right;
        }

        Bone B(HumanBodyBones id)
        {
            var t = animator.GetBoneTransform(id);
            return t ? new Bone { t = t, rest = t.localRotation } : null;
        }

        Vector3 Local(Vector3 world) => transform.InverseTransformDirection(world).normalized;
        Vector3 World(Vector3 local) => transform.TransformDirection(local);

        // Rotation about an axis given in this model's own space, applied in world space.
        void Turn(Bone b, float degrees, Vector3 localAxis)
        {
            if (b == null || Mathf.Abs(degrees) < 1e-3f) return;
            b.t.rotation = Quaternion.AngleAxis(degrees, World(localAxis)) * b.t.rotation;
        }

        void Turn(Bone b, Quaternion localRot)
        {
            if (b == null) return;
            Quaternion r = transform.rotation;
            b.t.rotation = r * localRot * Quaternion.Inverse(r) * b.t.rotation;
        }

        static void Reset(Bone b) { if (b != null) b.t.localRotation = b.rest; }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            Vector3 vel = controller ? controller.Velocity : Vector3.zero;
            vel.y = 0f;
            float speed = vel.magnitude;
            float walk = controller ? controller.walkSpeed : 3.5f;
            bool sprint = controller && controller.IsSprinting;
            bool aiming = raiseArmWhenAiming && controller && controller.IsAiming;

            // Stride: phase follows distance covered, swing amount follows speed.
            float stride = strideLength * (sprint ? 1.35f : 1f);
            _phase = Mathf.Repeat(_phase + speed / Mathf.Max(0.1f, stride) * dt, 1f);
            float targetSwing = Mathf.Clamp01(speed / Mathf.Max(0.1f, walk));
            _swing = Mathf.MoveTowards(_swing, targetSwing, dt * 6f);
            if (_swing < 0.02f) _phase = Mathf.MoveTowards(_phase, _phase > 0.5f ? 1f : 0f, dt);
            _aim = Mathf.MoveTowards(_aim, aiming ? 1f : 0f, dt * 6f);

            // Crouch depth comes from the controller's capsule height.
            float h = _cc ? _cc.height : 1.8f;
            float stand = controller ? controller.standHeight : 1.8f;
            float drop = Mathf.Max(0f, stand - h) * crouchHipShare;
            float crouchT = controller ? Mathf.Clamp01((stand - h) / Mathf.Max(0.01f, stand - controller.crouchHeight)) : 0f;
            float bend = Mathf.Acos(Mathf.Clamp((_legLength - drop) / _legLength, -1f, 1f)) * Mathf.Rad2Deg;

            float s = Mathf.Sin(_phase * Mathf.PI * 2f);
            float c = Mathf.Cos(_phase * Mathf.PI * 2f);
            float amp = (sprint ? sprintThighSwing : thighSwing) * _swing;

            // Thigh forward is a negative turn about the model's right axis; shin back is positive.
            float thighL = -amp * s - bend, thighR = amp * s - bend;
            float kneeL = kneeSwing * _swing * Mathf.Max(0f, c) + 2f * bend;
            float kneeR = kneeSwing * _swing * Mathf.Max(0f, -c) + 2f * bend;

            Reset(_hips); Reset(_spine); Reset(_chest);
            Reset(_thighL); Reset(_thighR); Reset(_shinL); Reset(_shinR); Reset(_footL); Reset(_footR);
            Reset(_armL); Reset(_armR); Reset(_foreL); Reset(_foreR);
            _hips.t.localPosition = _hipsRestPos;

            // Children first, each turned in the rest frame, so a parent's turn carries them along.
            Turn(_footL, -(thighL + kneeL) * 0.8f, Vector3.right);
            Turn(_footR, -(thighR + kneeR) * 0.8f, Vector3.right);
            Turn(_shinL, kneeL, Vector3.right);
            Turn(_shinR, kneeR, Vector3.right);
            Turn(_thighL, thighL, Vector3.right);
            Turn(_thighR, thighR, Vector3.right);

            float arm = armSwing * _swing * (sprint ? 1.6f : 1f);
            Turn(_foreL, -elbowBend - (sprint ? 50f : 10f * _swing), _foreAxisL);
            Turn(_foreR, Mathf.Lerp(-elbowBend - (sprint ? 50f : 10f * _swing), -5f, _aim), _foreAxisR);
            Turn(_armL, _armCorrL);
            Turn(_armL, arm * s, Vector3.right);
            Turn(_armR, Quaternion.Slerp(_armCorrR, _aimCorrR, _aim));
            Turn(_armR, -arm * s * (1f - _aim), Vector3.right);

            Bone spine = _spine ?? _chest;
            float lean = crouchSpineLean * crouchT + (sprint ? sprintLean : 3f * _swing);
            Turn(spine, lean, Vector3.right);
            Turn(_hips, 3f * _swing * s, Vector3.up);

            // Hips sit lowest when the legs are furthest apart.
            _hips.t.position += World(Vector3.down) * (drop + bob * _swing * Mathf.Abs(s));
        }
    }
}

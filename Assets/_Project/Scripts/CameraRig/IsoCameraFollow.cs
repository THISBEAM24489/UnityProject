using UnityEngine;

namespace Survival.CameraRig
{
    /// <summary>
    /// Fixed-angle isometric follow camera. Also feeds the wall cut-away shader so walls
    /// between the camera and the player are trimmed down and the player stays visible.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class IsoCameraFollow : MonoBehaviour
    {
        public Transform target;
        [Range(20f, 89f)] public float pitch = 55f;
        public float yaw = 45f;
        public float distance = 25f;
        public float orthographicSize = 6.5f;
        public float smoothTime = 0.12f;
        public Vector3 targetOffset = new Vector3(0f, 1f, 0f);

        [Header("Wall cut-away")]
        public bool cutAway = true;
        public float cutRadius = 2.6f;
        public float cutHeight = 0.9f;

        static readonly int CutEnabledId = Shader.PropertyToID("_CutEnabled");
        static readonly int CutCenterId = Shader.PropertyToID("_CutCenter");
        static readonly int CutParamsId = Shader.PropertyToID("_CutParams");

        Camera _cam;
        Vector3 _vel;

        void Awake()
        {
            _cam = GetComponent<Camera>();
            _cam.orthographic = true;
            _cam.orthographicSize = orthographicSize;
        }

        void Start() => Snap();

        void OnDisable() => Shader.SetGlobalFloat(CutEnabledId, 0f);

        Quaternion Rotation => Quaternion.Euler(pitch, yaw, 0f);

        Vector3 Desired => target.position + targetOffset - Rotation * Vector3.forward * distance;

        public void Snap()
        {
            if (!target) return;
            transform.SetPositionAndRotation(Desired, Rotation);
        }

        void LateUpdate()
        {
            if (!target) return;
            _cam.orthographicSize = orthographicSize;
            transform.rotation = Rotation;
            transform.position = Vector3.SmoothDamp(transform.position, Desired, ref _vel, smoothTime);

            Vector3 f = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Shader.SetGlobalFloat(CutEnabledId, cutAway ? 1f : 0f);
            Shader.SetGlobalVector(CutCenterId, target.position);
            Shader.SetGlobalVector(CutParamsId, new Vector4(f.x, f.z, cutRadius, cutHeight));
        }
    }
}

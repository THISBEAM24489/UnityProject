using UnityEngine;

namespace Survival.CameraRig
{
    /// <summary>
    /// Fixed-angle isometric follow camera. Walls that hide the player are faded by OccluderFader.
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

        Camera _cam;
        Vector3 _vel;

        void Awake()
        {
            _cam = GetComponent<Camera>();
            _cam.orthographic = true;
            _cam.orthographicSize = orthographicSize;
        }

        void Start() => Snap();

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
        }
    }
}

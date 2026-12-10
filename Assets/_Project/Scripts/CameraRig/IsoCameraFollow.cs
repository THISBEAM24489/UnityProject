using Survival.Player;
using UnityEngine;

namespace Survival.CameraRig
{
    /// <summary>
    /// Fixed-angle isometric follow camera with look-ahead: the view shifts toward where the player
    /// faces (further, and zoomed out, while aiming) so the vision cone stays on screen.
    /// Walls that hide the player are faded by OccluderFader.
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

        [Header("Look-ahead")]
        public float lookAhead = 2.5f;
        public float aimLookAhead = 5.5f;
        public float aimOrthographicSize = 8f;
        public float lookAheadSpeed = 4f;

        IsoPlayerController _controller;
        Vector3 _ahead;
        float _size;

        Camera _cam;
        Vector3 _vel;

        void Awake()
        {
            _cam = GetComponent<Camera>();
            _cam.orthographic = true;
            _cam.orthographicSize = orthographicSize;
            _size = orthographicSize;
        }

        void Start() => Snap();

        Quaternion Rotation => Quaternion.Euler(pitch, yaw, 0f);

        Vector3 Desired => target.position + targetOffset + _ahead - Rotation * Vector3.forward * distance;

        public void Snap()
        {
            if (!target) return;
            transform.SetPositionAndRotation(Desired, Rotation);
        }

        void LateUpdate()
        {
            if (!target) return;
            if (!_controller) _controller = target.GetComponent<IsoPlayerController>();
            bool aiming = _controller && _controller.IsAiming;

            float k = 1f - Mathf.Exp(-lookAheadSpeed * Time.deltaTime);
            Vector3 facing = Vector3.ProjectOnPlane(target.forward, Vector3.up).normalized;
            _ahead = Vector3.Lerp(_ahead, facing * (aiming ? aimLookAhead : lookAhead), k);
            _size = Mathf.Lerp(_size, aiming ? aimOrthographicSize : orthographicSize, k);
            _cam.orthographicSize = _size;
            transform.rotation = Rotation;
            transform.position = Vector3.SmoothDamp(transform.position, Desired, ref _vel, smoothTime);
        }
    }
}

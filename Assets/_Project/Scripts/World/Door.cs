using System.Collections.Generic;
using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Hinged door. The panel is a child of this transform (the hinge) and swings 90 degrees away
    /// from whoever opens it. A closed door blocks movement and line of sight (fog of war rays).
    /// </summary>
    public class Door : MonoBehaviour
    {
        public static readonly List<Door> All = new();

        [Tooltip("Direction from the hinge along the closed panel (world space, flat).")]
        public Vector3 panelDirection = Vector3.right;
        public float width = 0.9f;
        public float openAngle = 90f;
        public float swingSpeed = 300f;
        public bool startOpen;

        public bool IsOpen { get; private set; }
        [Tooltip("How far away opening or closing this door can be heard.")]
        public float noiseRadius = 10f;

        public Vector3 Center => transform.position + panelDirection.normalized * (width * 0.5f) + Vector3.up * 1f;

        Quaternion _closed;
        float _angle;
        float _targetAngle;

        void Awake()
        {
            _closed = transform.rotation;
            if (startOpen) { IsOpen = true; _targetAngle = _angle = openAngle; Apply(); }
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        /// <summary>Open away from the given position, or close if already open.</summary>
        public void Toggle(Vector3 fromPosition)
        {
            Noise.Emit(Center, noiseRadius, transform, Noise.Kind.Door);
            if (IsOpen) { IsOpen = false; _targetAngle = 0f; return; }
            Vector3 d = panelDirection.normalized;
            Vector3 normal = Vector3.Cross(Vector3.up, d);
            float userSide = Mathf.Sign(Vector3.Dot(fromPosition - transform.position, normal));
            // Rotating +angle about Y turns the panel toward -normal; pick the sign that swings away.
            Vector3 tipIfPositive = Quaternion.Euler(0f, openAngle, 0f) * d;
            _targetAngle = Vector3.Dot(tipIfPositive, normal) * userSide > 0f ? -openAngle : openAngle;
            IsOpen = true;
        }

        void Update()
        {
            if (Mathf.Approximately(_angle, _targetAngle)) return;
            _angle = Mathf.MoveTowards(_angle, _targetAngle, swingSpeed * Time.deltaTime);
            Apply();
        }

        void Apply() => transform.rotation = Quaternion.Euler(0f, _angle, 0f) * _closed;
    }
}

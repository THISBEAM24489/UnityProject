using UnityEngine;

namespace Survival.Player
{
    /// <summary>
    /// Thin line from the player's chest showing where they face. Short while moving around,
    /// a full laser to the first wall while aiming.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public class AimLine : MonoBehaviour
    {
        public IsoPlayerController controller;
        public float idleLength = 1.4f;
        public float aimMaxLength = 18f;
        [Tooltip("Line height as a share of eye height.")]
        public float chestRatio = 0.8f;
        public LayerMask blockers = ~((1 << 2) | (1 << 6)); // not player/actors, not glass

        LineRenderer _line;

        void Awake()
        {
            _line = GetComponent<LineRenderer>();
            _line.positionCount = 2;
            _line.useWorldSpace = true;
        }

        void LateUpdate()
        {
            if (!controller) return;
            Vector3 start = controller.transform.position + Vector3.up * (controller.EyeHeight * chestRatio);
            Vector3 dir = controller.transform.forward;
            float len = controller.IsAiming ? aimMaxLength : idleLength;
            if (Physics.Raycast(start, dir, out RaycastHit hit, len, blockers, QueryTriggerInteraction.Ignore))
                len = hit.distance;
            _line.SetPosition(0, start + dir * 0.35f);
            _line.SetPosition(1, start + dir * len);
            float w = controller.IsAiming ? 0.03f : 0.05f;
            _line.startWidth = w;
            _line.endWidth = controller.IsAiming ? w : 0f;
        }
    }
}

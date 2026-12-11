using UnityEngine;
using UnityEngine.InputSystem;

namespace Survival.Player
{
    /// <summary>
    /// White hand-held flashlight: a realtime spot light that follows the player's facing and casts soft shadows.
    /// F or gamepad d-pad up toggles it. The light is held in front of the chest, but is pulled back whenever
    /// a wall is between the chest and that spot, so it can never end up inside or past a wall and light the
    /// room behind it.
    /// </summary>
    [RequireComponent(typeof(Light))]
    public class Flashlight : MonoBehaviour
    {
        public bool startOn = true;
        [Tooltip("Smallest gap kept between the light and any wall. Realtime shadows from a light this close to a wall are unreliable, so closer than about 0.3 m lets light bleed into the next room.")]
        public float wallClearance = 0.32f;

        Light _light;
        InputAction _toggle;
        Vector3 _holdLocal;
        Transform _carrier;
        static readonly RaycastHit[] Hits = new RaycastHit[8];

        void Awake()
        {
            _light = GetComponent<Light>();
            _carrier = transform.parent;
            _holdLocal = transform.localPosition;
            _light.enabled = startOn;
            _toggle = new InputAction("Flashlight", InputActionType.Button);
            _toggle.AddBinding("<Keyboard>/f");
            _toggle.AddBinding("<Gamepad>/dpad/up");
            _toggle.performed += _ => _light.enabled = !_light.enabled;
        }

        void LateUpdate()
        {
            if (!_carrier) return;
            // From a point a little behind the chest towards where the hand holds the light.
            Vector3 fwd = _carrier.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 chest = _carrier.position + Vector3.up * _holdLocal.y - fwd * 0.2f;
            Vector3 hold = _carrier.TransformPoint(_holdLocal);
            Vector3 d = hold - chest; float dist = d.magnitude;
            float reach = dist;
            if (dist > 0.001f)
            {
                int n = Physics.SphereCastNonAlloc(chest, wallClearance, d / dist, Hits, dist, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                    if (Hits[i].distance > 0f && Hits[i].collider.transform.root != _carrier.root && Hits[i].distance < reach) reach = Hits[i].distance;
            }
            transform.position = chest + (dist > 0.001f ? d / dist * reach : Vector3.zero);
        }

        void OnEnable() => _toggle.Enable();
        void OnDisable() => _toggle.Disable();
        void OnDestroy() => _toggle.Dispose();
    }
}

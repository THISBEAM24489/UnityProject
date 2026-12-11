using UnityEngine;
using UnityEngine.InputSystem;

namespace Survival.Player
{
    /// <summary>
    /// White hand-held flashlight: a realtime spot light that follows the player's facing and casts soft shadows.
    /// F or gamepad d-pad up toggles it.
    /// </summary>
    [RequireComponent(typeof(Light))]
    public class Flashlight : MonoBehaviour
    {
        public bool startOn = true;

        Light _light;
        InputAction _toggle;

        void Awake()
        {
            _light = GetComponent<Light>();
            _light.enabled = startOn;
            _toggle = new InputAction("Flashlight", InputActionType.Button);
            _toggle.AddBinding("<Keyboard>/f");
            _toggle.AddBinding("<Gamepad>/dpad/up");
            _toggle.performed += _ => _light.enabled = !_light.enabled;
        }

        void OnEnable() => _toggle.Enable();
        void OnDisable() => _toggle.Disable();
        void OnDestroy() => _toggle.Dispose();
    }
}

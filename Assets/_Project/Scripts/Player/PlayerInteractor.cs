using Survival.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Survival.Player
{
    /// <summary>
    /// Opens and closes the nearest door in reach. E on PC, gamepad west button, mobile USE button.
    /// Shows a short prompt on the HUD while a door is in reach.
    /// </summary>
    public class PlayerInteractor : MonoBehaviour
    {
        public float reach = 1.6f;
        public Text prompt;

        InputAction _use;
        Door _nearest;

        void Awake()
        {
            _use = new InputAction("Use", InputActionType.Button);
            _use.AddBinding("<Keyboard>/e");
            _use.AddBinding("<Gamepad>/buttonWest");
            _use.performed += _ => { if (_nearest) _nearest.Toggle(transform.position); };
        }

        void OnEnable() => _use.Enable();
        void OnDisable() => _use.Disable();
        void OnDestroy() => _use.Dispose();

        void Update()
        {
            _nearest = null;
            float best = reach;
            Vector3 p = transform.position + Vector3.up;
            foreach (var door in Door.All)
            {
                float d = Vector3.Distance(p, door.Center);
                if (d < best) { best = d; _nearest = door; }
            }

            if (prompt)
            {
                prompt.enabled = _nearest;
                if (_nearest) prompt.text = _nearest.IsOpen ? "[E] Close door" : "[E] Open door";
            }
        }
    }
}

using UnityEngine;
using UnityEngine.InputSystem;

namespace Survival.UI
{
    /// <summary>
    /// Shows the on-screen joystick and sprint button on touch devices.
    /// On PC press F2 to toggle them, for testing touch controls with the mouse.
    /// </summary>
    public class MobileControls : MonoBehaviour
    {
        public GameObject controlsRoot;
        public bool forceShow;

        void Start() => Refresh();

        void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame)
            {
                forceShow = !forceShow;
                Refresh();
            }
        }

        void Refresh()
        {
            bool touch = Application.isMobilePlatform || Touchscreen.current != null;
            if (controlsRoot) controlsRoot.SetActive(touch || forceShow);
        }
    }
}

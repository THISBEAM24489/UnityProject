using UnityEngine;
using UnityEngine.Rendering;

namespace Survival.Player
{
    /// <summary>
    /// A real light for a character's flashlight: a warm, narrow URP spot light with soft edges and
    /// shadows, held at chest height and tilted a little down. It only lights things; what the
    /// player can see is still decided by FogOfWar's wider cone.
    /// On mobile only the local player's flashlight casts shadows (hard, low resolution), so other
    /// characters' lights stay cheap.
    /// </summary>
    [RequireComponent(typeof(Light))]
    public class Flashlight : MonoBehaviour
    {
        [Tooltip("True for the player this device controls.")]
        public bool isLocalPlayer = true;
        [Tooltip("Full beam angle in degrees.")]
        public float beamAngle = 40f;
        [Tooltip("Inner angle at full strength; the gap to beamAngle is the soft edge.")]
        public float innerAngle = 24f;
        public float range = 10f;
        public float intensity = 18f;
        public Color color = new Color(1f, 0.93f, 0.8f);
        [Tooltip("Degrees the beam points below horizontal.")]
        public float tilt = 12f;
        public bool on = true;

        Light _light;

        void Awake()
        {
            _light = GetComponent<Light>();
            Apply();
        }

        void OnValidate()
        {
            if (!_light) _light = GetComponent<Light>();
            if (_light) Apply();
        }

        void Apply()
        {
            _light.type = LightType.Spot;
            _light.spotAngle = beamAngle;
            _light.innerSpotAngle = Mathf.Min(innerAngle, beamAngle - 1f);
            _light.range = range;
            _light.intensity = intensity;
            _light.color = color;
            _light.enabled = on;
            transform.localRotation = Quaternion.Euler(tilt, 0f, 0f);

            bool mobile = Application.isMobilePlatform;
            if (mobile && !isLocalPlayer) _light.shadows = LightShadows.None;
            else _light.shadows = mobile ? LightShadows.Hard : LightShadows.Soft;
            _light.shadowStrength = 1f;
            _light.shadowNearPlane = 0.2f;
            _light.shadowResolution = mobile ? LightShadowResolution.Low : LightShadowResolution.High;
            _light.renderMode = LightRenderMode.ForcePixel;
        }
    }
}

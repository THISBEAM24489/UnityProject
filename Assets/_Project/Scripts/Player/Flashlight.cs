using Survival.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Survival.Player
{
    /// <summary>
    /// White hand-held flashlight: a realtime spot light that follows the player's facing and casts soft shadows.
    /// F or gamepad d-pad up toggles it. The light is held in front of the chest, but is pulled back whenever
    /// a wall is between the chest and that spot, so it can never end up inside or past a wall and light the
    /// room behind it.
    /// All settings below drive the Light (and its visible beam) and can be changed live in Play mode.
    /// </summary>
    [ExecuteAlways, RequireComponent(typeof(Light))]
    public class Flashlight : MonoBehaviour
    {
        [Header("On / off")]
        [Tooltip("Whether the flashlight is on when the game starts. F toggles it in play.")]
        public bool startOn = true;

        [Header("Light")]
        [Tooltip("Brightness of the light.")]
        [Range(0f, 300f)] public float intensity = 90f;
        [Tooltip("How far the light reaches, in metres.")]
        [Range(1f, 40f)] public float range = 14f;
        [Tooltip("Width of the whole lit cone, in degrees.")]
        [Range(10f, 150f)] public float beamAngle = 60f;
        [Tooltip("Width of the bright, fully lit centre of the cone. Lower = softer edge; equal to Beam Angle = hard edge.")]
        [Range(1f, 150f)] public float innerAngle = 26f;
        [Tooltip("Colour temperature in Kelvin. ~3000 warm yellow, 6500 neutral white, 9000+ cold blue.")]
        [Range(1500f, 12000f)] public float temperature = 6500f;
        [Tooltip("Tint on top of the temperature.")]
        public Color tint = Color.white;

        [Header("Shadows")]
        [Tooltip("1 = walls block all of the light. Below 1, that share of the light passes through walls.")]
        [Range(0f, 1f)] public float shadowStrength = 1f;
        [Tooltip("Shadow edge quality. Hard is cheapest; High is softest.")]
        public ShadowQuality shadowSoftness = ShadowQuality.SoftHigh;

        public enum ShadowQuality { Hard, SoftLow, SoftMedium, SoftHigh }

        [Header("Holding")]
        [Tooltip("Where the light sits relative to the player: x = right, y = height, z = forward (metres).")]
        public Vector3 holdOffset = new Vector3(0.2f, 1.3f, 0.3f);
        [Tooltip("How far the light points down toward the floor, in degrees.")]
        [Range(-10f, 80f)] public float tiltDown = 24f;
        [Tooltip("Smallest gap kept between the light and any wall. Closer than about 0.3 m and light can bleed into the next room.")]
        [Range(0.1f, 0.6f)] public float wallClearance = 0.32f;

        [Header("Visible beam")]
        [Tooltip("Show the soft visible cone of light in the air.")]
        public bool showBeam = true;
        [Tooltip("How bright the visible cone is.")]
        [Range(0f, 2f)] public float beamStrength = 0.6f;

        Light _light;
        LightBeam _beam;
        InputAction _toggle;
        Transform _carrier;
        static readonly RaycastHit[] Hits = new RaycastHit[8];

        void Awake()
        {
            _light = GetComponent<Light>();
            _carrier = transform.parent;
            if (!Application.isPlaying) return;
            _light.enabled = startOn;
            _toggle = new InputAction("Flashlight", InputActionType.Button);
            _toggle.AddBinding("<Keyboard>/f");
            _toggle.AddBinding("<Gamepad>/dpad/up");
            _toggle.performed += _ => _light.enabled = !_light.enabled;
        }

        void OnValidate()
        {
            innerAngle = Mathf.Min(innerAngle, beamAngle);
            Apply();
        }

        /// <summary>Pushes every setting onto the Light and the beam.</summary>
        void Apply()
        {
            if (!_light) _light = GetComponent<Light>();
            if (!_light) return;
            _light.intensity = intensity;
            _light.range = range;
            _light.spotAngle = beamAngle;
            _light.innerSpotAngle = Mathf.Min(innerAngle, beamAngle);
            _light.useColorTemperature = true;
            _light.colorTemperature = temperature;
            _light.color = tint;
            _light.shadowStrength = shadowStrength;
            _light.shadows = shadowSoftness == ShadowQuality.Hard ? LightShadows.Hard : LightShadows.Soft;
            if (_light.TryGetComponent(out UniversalAdditionalLightData data))
                data.softShadowQuality = shadowSoftness switch
                {
                    ShadowQuality.SoftLow => SoftShadowQuality.Low,
                    ShadowQuality.SoftMedium => SoftShadowQuality.Medium,
                    _ => SoftShadowQuality.High,
                };
            transform.localRotation = Quaternion.Euler(tiltDown, 0f, 0f);

            if (!_beam) _beam = GetComponentInChildren<LightBeam>(true);
            if (_beam)
            {
                _beam.intensity = beamStrength;
                _beam.gameObject.SetActive(showBeam);
            }
        }

        void LateUpdate()
        {
            Apply();
            if (!_carrier) _carrier = transform.parent;
            if (!_carrier) return;
            if (!Application.isPlaying) { transform.localPosition = holdOffset; return; }

            // From a point a little behind the chest towards where the hand holds the light.
            Vector3 fwd = _carrier.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 chest = _carrier.position + Vector3.up * holdOffset.y - fwd * 0.2f;
            Vector3 hold = _carrier.TransformPoint(holdOffset);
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

        void OnEnable() => _toggle?.Enable();
        void OnDisable() => _toggle?.Disable();
        void OnDestroy() => _toggle?.Dispose();
    }
}

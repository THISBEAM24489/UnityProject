using Survival.Fog;
using Survival.Player;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Survival.World
{
    /// <summary>
    /// Night storm look: dim moonlight, the baked daytime light faded out, a desaturated cool grade with grain,
    /// a shadow-casting flashlight on the player, rain, snow and wet patches on outdoor ground, and the odd
    /// lightning flash. Disable this component (or its GameObject) to get the daytime look back.
    /// </summary>
    public class NightMode : MonoBehaviour
    {
        [Header("Scene")]
        public Light sun;
        public IsoPlayerController player;
        public FogOfWar fog;
        public Camera mainCamera;
        public Material rainMaterial;

        [Header("Night light")]
        public Color moonColour = new Color(0.55f, 0.65f, 0.9f);
        public float moonIntensity = 0.32f;
        [Tooltip("How much of the baked (daytime) bounce and probe light is removed.")]
        [Range(0f, 1f)] public float bakedDim = 0.78f;
        [Range(0f, 1f)] public float snow = 0.6f;
        [Range(0f, 1f)] public float wet = 1f;

        [Header("Flashlight")]
        public float flashIntensity = 40f;
        public float flashRange = 18f;
        public float flashAngle = 70f;
        public Color flashColour = new Color(1f, 0.95f, 0.86f);

        [Header("Storm")]
        public bool rain = true;
        public bool lightning = true;

        // daytime values, restored on disable
        Color _sunCol; float _sunInt; Color _camBg; float _ambient;
        float _memColour, _memBright, _unseen; Color _mist, _outline;
        Light _flash, _spill;
        Volume _grade;
        ParticleSystem _rain;
        float _nextFlash, _flashT;

        void OnEnable()
        {
            if (sun) { _sunCol = sun.color; _sunInt = sun.intensity; sun.color = moonColour; sun.intensity = moonIntensity; }
            if (mainCamera) { _camBg = mainCamera.backgroundColor; mainCamera.backgroundColor = new Color(0.035f, 0.04f, 0.05f); }
            _ambient = RenderSettings.ambientIntensity; RenderSettings.ambientIntensity = 0.35f;
            Shader.SetGlobalVector("_Night", new Vector4(bakedDim, snow, wet, 0f));
            if (fog)
            {
                _memColour = fog.mapMemoryColour; _memBright = fog.mapMemoryBrightness; _unseen = fog.mapUnseenScene;
                _mist = fog.mapMistColour; _outline = fog.mapWallOutline;
                fog.mapMemoryColour = 0.1f; fog.mapMemoryBrightness = 0.55f; fog.mapUnseenScene = 0.35f;
                fog.mapMistColour = new Color(0.045f, 0.05f, 0.06f);
                fog.mapWallOutline = new Color(0.32f, 0.34f, 0.37f);
            }
            if (player) BuildFlashlight();
            BuildGrade();
            if (rain && rainMaterial) BuildRain();
            _nextFlash = Time.time + Random.Range(6f, 14f);
        }

        void OnDisable()
        {
            if (sun) { sun.color = _sunCol; sun.intensity = _sunInt; }
            if (mainCamera) mainCamera.backgroundColor = _camBg;
            RenderSettings.ambientIntensity = _ambient;
            Shader.SetGlobalVector("_Night", Vector4.zero);
            if (fog)
            {
                fog.mapMemoryColour = _memColour; fog.mapMemoryBrightness = _memBright; fog.mapUnseenScene = _unseen;
                fog.mapMistColour = _mist; fog.mapWallOutline = _outline;
            }
            if (_flash) Destroy(_flash.gameObject);
            if (_spill) Destroy(_spill.gameObject);
            if (_grade) { Destroy(_grade.sharedProfile); Destroy(_grade.gameObject); }
            if (_rain) Destroy(_rain.gameObject);
        }

        void BuildFlashlight()
        {
            var parent = player.visual ? player.visual : player.transform;
            var go = new GameObject("Flashlight") { layer = 2 };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0.18f, 1.35f, 0.3f);
            go.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);   // tipped down so the pool lands ahead
            _flash = go.AddComponent<Light>();
            _flash.type = LightType.Spot;
            _flash.spotAngle = flashAngle; _flash.innerSpotAngle = flashAngle * 0.35f;
            _flash.range = flashRange; _flash.intensity = flashIntensity; _flash.color = flashColour;
            _flash.shadows = LightShadows.Soft; _flash.shadowStrength = 1f; _flash.shadowNearPlane = 0.2f;
            _flash.renderMode = LightRenderMode.ForcePixel;
            _flash.name = "Flashlight";
            // Faint spill so the player's own surroundings are not pitch black.
            var s = new GameObject("FlashSpill") { layer = 2 };
            s.transform.SetParent(player.transform, false);
            s.transform.localPosition = new Vector3(0f, 1.6f, 0f);
            _spill = s.AddComponent<Light>();
            _spill.type = LightType.Point; _spill.range = 3.5f; _spill.intensity = 0.6f; _spill.color = flashColour;
            _spill.shadows = LightShadows.None;
        }

        void BuildGrade()
        {
            var p = ScriptableObject.CreateInstance<VolumeProfile>();
            var tm = p.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.ACES);
            var ca = p.Add<ColorAdjustments>(true);
            ca.postExposure.Override(0.35f); ca.contrast.Override(28f); ca.saturation.Override(-72f);
            ca.colorFilter.Override(new Color(0.88f, 0.93f, 1f));
            var wb = p.Add<WhiteBalance>(true); wb.temperature.Override(-18f);
            var lgg = p.Add<LiftGammaGain>(true); lgg.lift.Override(new Vector4(0.95f, 0.98f, 1.05f, 0.02f));
            var vg = p.Add<Vignette>(true); vg.intensity.Override(0.38f); vg.smoothness.Override(0.5f);
            var fg = p.Add<FilmGrain>(true); fg.type.Override(FilmGrainLookup.Medium1); fg.intensity.Override(0.45f); fg.response.Override(0.6f);
            var bl = p.Add<Bloom>(true); bl.threshold.Override(0.95f); bl.intensity.Override(0.9f); bl.scatter.Override(0.72f);
            var go = new GameObject("NightGrade");
            go.transform.SetParent(transform, false);
            _grade = go.AddComponent<Volume>();
            _grade.isGlobal = true; _grade.priority = 100f; _grade.sharedProfile = p;
        }

        void BuildRain()
        {
            var go = new GameObject("Rain") { layer = 2 };
            go.transform.SetParent(transform, false);
            _rain = go.AddComponent<ParticleSystem>();
            _rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            bool mobile = Application.isMobilePlatform;
            var main = _rain.main;
            main.loop = true; main.playOnAwake = true;
            main.startLifetime = 0.7f; main.startSpeed = 0f;
            main.startSize3D = true;
            main.startSizeX = 0.02f; main.startSizeY = 0.45f; main.startSizeZ = 0.02f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = mobile ? 900 : 2500;
            var vel = _rain.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-2.5f); vel.y = new ParticleSystem.MinMaxCurve(-24f); vel.z = new ParticleSystem.MinMaxCurve(-1f);
            var em = _rain.emission; em.rateOverTime = mobile ? 500f : 1200f;
            var sh = _rain.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(34f, 0.1f, 34f);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.02f; r.lengthScale = 1f;
            r.sharedMaterial = rainMaterial;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            _rain.Play();
        }

        void LateUpdate()
        {
            if (_rain && player) _rain.transform.position = player.transform.position + Vector3.up * 14f;
            if (!lightning || !sun) return;
            if (Time.time >= _nextFlash)
            {
                _flashT = 0.45f;
                _nextFlash = Time.time + Random.Range(9f, 22f);
            }
            if (_flashT > 0f)
            {
                _flashT -= Time.deltaTime;
                // two quick flickers, then back to moonlight
                float k = _flashT > 0.3f ? 1f : _flashT > 0.2f ? 0.15f : _flashT > 0.08f ? 0.7f : 0f;
                sun.intensity = Mathf.Lerp(moonIntensity, 1.6f, k);
            }
        }
    }
}

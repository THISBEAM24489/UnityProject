using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Survival.World
{
    /// <summary>
    /// Switches a scene between two baked lighting sets (night and day): lightmaps, light probes,
    /// reflection probes and ambient, plus the realtime sun, night-only lights and per-room grade volumes.
    /// Built and baked by Survival > Office > Day/Night (bake both). Pick the mode in the Inspector,
    /// or call <see cref="SetMode"/> from gameplay, e.g. when a raid starts.
    /// </summary>
    [ExecuteAlways]
    public class DayNightLighting : MonoBehaviour
    {
        public enum Mode { Night, Day }

        [Serializable]
        public class LightingSet
        {
            public Texture2D[] lightmapColor = new Texture2D[0];
            public Texture2D[] lightmapDir = new Texture2D[0];
            [HideInInspector] public float[] probeCoefficients = new float[0];   // 27 per light probe
            public Texture[] reflections = new Texture[0];                      // one per entry in reflectionProbes
            public Color ambientSky, ambientEquator, ambientGround;
            public float reflectionIntensity = 0.3f;
            [Tooltip("Weight of the per-room grade volumes in this mode.")]
            [Range(0f, 1f)] public float roomGradeWeight = 1f;
            public bool IsBaked => lightmapColor != null && lightmapColor.Length > 0;
        }

        public Mode mode = Mode.Night;
        public LightingSet night = new LightingSet();
        public LightingSet day = new LightingSet();

        [Header("Scene objects")]
        public Light sun;
        [Tooltip("Active only at night (lamps, screens, moon).")]
        public GameObject[] nightOnly = new GameObject[0];
        public ReflectionProbe[] reflectionProbes = new ReflectionProbe[0];
        public Volume[] roomGradeVolumes = new Volume[0];

        int _applied = -1;

        void OnEnable() { _applied = -1; Apply(); }
        void OnValidate() { _applied = -1; }
        void Update() { if (_applied != (int)mode) Apply(); }

        public void SetMode(Mode m) { mode = m; Apply(); }

        public void Apply()
        {
            _applied = (int)mode;
            bool isDay = mode == Mode.Day;
            var set = isDay ? day : night;

            if (sun) { sun.gameObject.SetActive(isDay); sun.enabled = true; }
            foreach (var go in nightOnly) if (go) go.SetActive(!isDay);
            foreach (var v in roomGradeVolumes) if (v) v.weight = set.roomGradeWeight;
            if (!set.IsBaked) return;

            var maps = new LightmapData[set.lightmapColor.Length];
            for (int i = 0; i < maps.Length; i++)
                maps[i] = new LightmapData
                {
                    lightmapColor = set.lightmapColor[i],
                    lightmapDir = i < set.lightmapDir.Length ? set.lightmapDir[i] : null,
                };
            LightmapSettings.lightmaps = maps;

            var probes = LightmapSettings.lightProbes;
            if (probes && set.probeCoefficients.Length == probes.count * 27)
            {
                var sh = new SphericalHarmonicsL2[probes.count];
                for (int p = 0, k = 0; p < sh.Length; p++)
                    for (int c = 0; c < 3; c++)
                        for (int j = 0; j < 9; j++)
                            sh[p][c, j] = set.probeCoefficients[k++];
                probes.bakedProbes = sh;
            }

            for (int i = 0; i < reflectionProbes.Length && i < set.reflections.Length; i++)
                if (reflectionProbes[i] && set.reflections[i]) reflectionProbes[i].bakedTexture = set.reflections[i];

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = set.ambientSky;
            RenderSettings.ambientEquatorColor = set.ambientEquator;
            RenderSettings.ambientGroundColor = set.ambientGround;
            RenderSettings.reflectionIntensity = set.reflectionIntensity;
        }

        /// <summary>Flattens the current baked light probes, for the bake tool.</summary>
        public static float[] CaptureProbes()
        {
            var probes = LightmapSettings.lightProbes;
            if (!probes) return new float[0];
            var sh = probes.bakedProbes;
            var f = new float[sh.Length * 27];
            for (int p = 0, k = 0; p < sh.Length; p++)
                for (int c = 0; c < 3; c++)
                    for (int j = 0; j < 9; j++)
                        f[k++] = sh[p][c, j];
            return f;
        }
    }
}

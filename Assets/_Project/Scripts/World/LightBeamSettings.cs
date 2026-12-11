using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// One switch and one strength slider for every <see cref="LightBeam"/> in the scene
    /// (window shafts and the flashlight cone). Lives on the "LightBeams" object.
    /// </summary>
    [ExecuteAlways]
    public class LightBeamSettings : MonoBehaviour
    {
        public static bool On = true;
        public static float Strength = 1f;

        [Tooltip("Show the visible light beams.")]
        public bool showBeams = true;
        [Range(0f, 3f)] public float strength = 1f;

        void OnEnable() => Push();
        void OnValidate() => Push();
        void Update() => Push();
        void OnDisable() { On = false; }

        void Push() { On = showBeams && isActiveAndEnabled; Strength = strength; }
    }
}

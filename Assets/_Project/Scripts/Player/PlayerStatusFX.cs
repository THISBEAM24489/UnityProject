using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Survival.Player
{
    /// <summary>
    /// Screen effects driven by the player's state, by fading the weight of two global volumes:
    /// low health (red pulsing vignette, faded colour) and stealth (cool, darker edges while crouching).
    /// Health has no damage source yet: set <see cref="health"/> from gameplay, or use [ and ] in the editor and dev builds.
    /// </summary>
    public class PlayerStatusFX : MonoBehaviour
    {
        [Range(0f, 1f)] public float health = 1f;
        [Tooltip("Health below which the low-health effect starts.")]
        public float lowHealthStart = 0.5f;
        public Volume lowHealthVolume;
        public Volume stealthVolume;
        public float fadeSpeed = 3f;

        IsoPlayerController _player;
        float _stealth;

        void Awake()
        {
            _player = GetComponent<IsoPlayerController>();
            if (lowHealthVolume) lowHealthVolume.weight = 0f;
            if (stealthVolume) stealthVolume.weight = 0f;
        }

        void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftBracketKey.wasPressedThisFrame) health = Mathf.Clamp01(health - 0.2f);
                if (kb.rightBracketKey.wasPressedThisFrame) health = Mathf.Clamp01(health + 0.2f);
            }
#endif
            if (lowHealthVolume)
            {
                float hurt = Mathf.Clamp01(1f - health / Mathf.Max(0.01f, lowHealthStart));
                float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * Mathf.Lerp(2f, 7f, hurt));
                lowHealthVolume.weight = hurt * (hurt > 0f ? pulse : 0f);
            }
            if (stealthVolume)
            {
                float target = _player && _player.IsCrouching ? 1f : 0f;
                _stealth = Mathf.MoveTowards(_stealth, target, fadeSpeed * Time.deltaTime);
                stealthVolume.weight = _stealth;
            }
        }
    }
}

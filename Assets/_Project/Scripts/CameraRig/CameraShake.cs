using UnityEngine;

namespace Survival.CameraRig
{
    /// <summary>
    /// Small rotational shake for hits. Runs after IsoCameraFollow, which sets the camera's rotation every
    /// frame, so the jitter never accumulates.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class CameraShake : MonoBehaviour
    {
        float _angle, _time, _left;
        float _seed;

        /// <summary>Shakes by up to <paramref name="angle"/> degrees, fading out over <paramref name="seconds"/>.</summary>
        public void Shake(float angle, float seconds)
        {
            _angle = Mathf.Max(_angle * (_time > 0f ? _left / _time : 0f), angle);
            _time = _left = Mathf.Max(0.01f, seconds);
            _seed = Random.value * 100f;
        }

        void LateUpdate()
        {
            if (_left <= 0f) return;
            _left -= Time.deltaTime;
            float k = Mathf.Clamp01(_left / _time);
            float t = (Time.time + _seed) * 40f;
            float pitch = (Mathf.PerlinNoise(t, 0.3f) - 0.5f) * 2f * _angle * k;
            float yaw = (Mathf.PerlinNoise(0.7f, t) - 0.5f) * 2f * _angle * k;
            transform.rotation = transform.rotation * Quaternion.Euler(pitch, yaw, 0f);
        }
    }
}

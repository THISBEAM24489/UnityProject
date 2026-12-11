using System.Collections.Generic;
using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Transparent copies of Shader Graph / URP Lit materials (the Synty ones), faded through _BaseColor's alpha.
    /// Used to fade things that have no dither or dissolve in their own shader. Copies are shared and cached.
    /// </summary>
    public static class SeeThroughMaterials
    {
        static readonly int SurfaceId = Shader.PropertyToID("_Surface");
        public static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly Dictionary<Material, Material> Cache = new();

        public static bool CanFade(Material m) => m && m.HasProperty(SurfaceId) && m.HasProperty(BaseColorId);

        /// <summary>A transparent copy of m (or m itself when it can't be faded this way).</summary>
        public static Material Of(Material m)
        {
            if (!CanFade(m)) return m;
            if (Cache.TryGetValue(m, out var c) && c) return c;
            c = new Material(m) { name = m.name + " (see-through)", renderQueue = 3000 };
            c.SetFloat(SurfaceId, 1f);
            c.SetFloat("_Blend", 0f);
            c.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            c.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            c.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            c.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            c.SetFloat("_ZWrite", 0f);
            c.SetFloat("_AlphaClip", 0f);
            c.DisableKeyword("_ALPHATEST_ON");
            c.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            c.SetOverrideTag("RenderType", "Transparent");
            c.SetShaderPassEnabled("DepthOnly", false);
            Cache[m] = c;
            return c;
        }

        /// <summary>Sets opacity (1 = solid) on every sub-material of r through per-material property blocks.</summary>
        public static void SetOpacity(Renderer r, float opacity, MaterialPropertyBlock mpb)
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (!m || !m.HasProperty(BaseColorId)) continue;
                r.GetPropertyBlock(mpb, i);
                var col = m.GetColor(BaseColorId); col.a *= opacity;
                mpb.SetColor(BaseColorId, col);
                r.SetPropertyBlock(mpb, i);
            }
        }

        /// <summary>Removes every property block from r, so it can go back into the SRP batcher.</summary>
        public static void Clear(Renderer r)
        {
            int n = r.sharedMaterials.Length;
            for (int i = 0; i < n; i++) r.SetPropertyBlock(null, i);
            r.SetPropertyBlock(null);
        }
    }
}
